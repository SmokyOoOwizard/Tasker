#!/usr/bin/env python3
"""Build a balanced VSTest filter and runsettings for one .NET test CI shard.

The workflow first runs `dotnet vstest --ListTests` (on the built test DLL)
and passes that output to this script. Every discovered method is
assigned to exactly one shard; methods are packed greedily by measured duration
(longest first) into the least-loaded bucket.

The weights come from scripts/ci/dotnet-test-weights.json. A new test method in
a known class uses that class's average weight; a new class uses the default.
The assignment is deterministic, so every matrix job computes the same buckets
and no test is lost or duplicated when new tests are added.
"""

from __future__ import annotations

import argparse
import heapq
import json
from collections import defaultdict
from pathlib import Path
import xml.etree.ElementTree as ET


DEFAULT_WEIGHTS = Path(__file__).with_name("dotnet-test-weights.json")
TEST_PREFIX = "Tasker.Tests."


def read_methods(path: Path) -> set[str]:
    """Extract unique fully-qualified test methods from `dotnet test --list-tests`.

    xUnit theory rows append their arguments, e.g. ``Class.Method(storage: "files")``;
    VSTest filters match the method without arguments. Lines containing arguments
    are reduced to the part before the first ``(``. The listing header and the
    "Test run for ..." preamble are ignored.
    """
    methods: set[str] = set()
    started = False
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        text = line.strip()
        if text == "The following Tests are available:":
            started = True
            continue
        if not started or not text.startswith(TEST_PREFIX):
            continue
        method = text.split("(", 1)[0].strip()
        if method:
            methods.add(method)
    if not methods:
        raise SystemExit(f"no {TEST_PREFIX}* tests found in {path}; check the --list-tests output")
    return methods


def partition(
    methods: set[str], weights: dict[str, int], default_weight_ms: int, count: int
) -> tuple[list[list[str]], list[int]]:
    """Return deterministic shard method lists and their (serial) weight sums."""
    if count < 1:
        raise ValueError("count must be positive")
    class_sums: dict[str, int] = defaultdict(int)
    class_counts: dict[str, int] = defaultdict(int)
    for name, weight in weights.items():
        cls = name.rsplit(".", 1)[0]
        class_sums[cls] += weight
        class_counts[cls] += 1
    def weight_of(method: str) -> int:
        if method in weights:
            return int(weights[method])
        cls = method.rsplit(".", 1)[0]
        if class_counts.get(cls):
            return max(1, class_sums[cls] // class_counts[cls])
        return default_weight_ms

    buckets: list[list[str]] = [[] for _ in range(count)]
    loads = [0] * count
    heap = [(0, index) for index in range(count)]
    heapq.heapify(heap)
    for method in sorted(methods, key=lambda name: (-weight_of(name), name)):
        load, index = heapq.heappop(heap)
        buckets[index].append(method)
        loads[index] += weight_of(method)
        heapq.heappush(heap, (loads[index], index))
    return buckets, loads


def filter_for(methods: list[str]) -> str:
    # Exact equality avoids a shorter method name silently selecting a longer
    # method in another shard. VSTest matches all theory rows by this FQN.
    return "|".join(f"FullyQualifiedName={name}" for name in sorted(methods))


def write_runsettings(path: Path, test_filter: str) -> None:
    settings = ET.Element("RunSettings")
    configuration = ET.SubElement(settings, "RunConfiguration")
    ET.SubElement(configuration, "TestCaseFilter").text = test_filter
    # Preserve the hang protection of the old `dotnet test --blame-hang-...`
    # invocation when tests are run directly with `dotnet vstest`: a test stuck
    # for more than 10 minutes fails its shard and leaves Sequence.xml instead
    # of occupying a runner indefinitely.
    collection = ET.SubElement(settings, "DataCollectionRunSettings")
    collectors = ET.SubElement(collection, "DataCollectors")
    collector = ET.SubElement(
        collectors, "DataCollector", friendlyName="blame", enabled="true"
    )
    collector_configuration = ET.SubElement(collector, "Configuration")
    ET.SubElement(
        collector_configuration,
        "CollectDumpOnTestSessionHang",
        TestTimeout="10m",
        HangDumpType="none",
    )
    ET.indent(settings, space="  ")
    ET.ElementTree(settings).write(path, encoding="utf-8", xml_declaration=True)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--shard", type=int, required=True, help="1-based shard number")
    parser.add_argument("--count", type=int, required=True, help="total number of shards")
    parser.add_argument("--test-list", type=Path, required=True, help="output of dotnet test --list-tests")
    parser.add_argument("--runsettings", type=Path, required=True, help="runsettings path to write")
    parser.add_argument("--weights", type=Path, default=DEFAULT_WEIGHTS)
    parser.add_argument("--platform", default="", help="platform name, for the log line only")
    args = parser.parse_args()
    if not 1 <= args.shard <= args.count:
        parser.error("--shard must be between 1 and --count")

    data = json.loads(args.weights.read_text(encoding="utf-8"))
    weights = dict(data["weights"])
    default_weight_ms = int(data.get("default_weight_ms", 1000))
    methods = read_methods(args.test_list)
    buckets, loads = partition(methods, weights, default_weight_ms, args.count)
    assigned = sum(len(bucket) for bucket in buckets)
    if assigned != len(methods) or len(set().union(*map(set, buckets))) != len(methods):
        raise SystemExit("internal shard partition lost or duplicated a test method")

    chosen = buckets[args.shard - 1]
    if not chosen:
        raise SystemExit(f"shard {args.shard}/{args.count} is empty")
    write_runsettings(args.runsettings, filter_for(chosen))
    known = sum(1 for name in chosen if name in data["weights"])
    platform = f"{args.platform} " if args.platform else ""
    print(
        f"{platform}shard {args.shard}/{args.count}: {len(chosen)}/{len(methods)} methods, "
        f"measured test weight {loads[args.shard - 1] / 1000:.0f}s, "
        f"{len(chosen) - known} method(s) without a measured weight"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
