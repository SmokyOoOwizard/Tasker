using System.CommandLine;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tasker.Core;
using Tasker.Core.Fields;
using Tasker.Core.Links;
using Tasker.Core.Statuses;
using Tasker.Core.Tasks;

namespace Tasker.Cli.Commands;

internal static class TaskImport
{
    internal record Row(int Line, JsonObject Data);

    internal static Command Build(GlobalOptions g)
    {
        var file = new Argument<string>("file") { Description = "JSON array, JSON Lines or CSV file; - reads JSON/JSONL from stdin" };
        var format = new Option<string?>("--format") { Description = "Input format: json, jsonl or csv (inferred from extension or content)" };
        var dry = new Option<bool>("--dry-run") { Description = "Validate without writing" };
        var cont = new Option<bool>("--continue") { Description = "Continue after invalid rows; valid rows are committed separately" };
        return Kit.Leaf(g, "import", "Imports tasks", c => { c.Arguments.Add(file); c.Options.Add(format); c.Options.Add(dry); c.Options.Add(cont); }, async (parse, ctx) =>
        {
            var path = parse.GetRequiredValue(file);
            var text = path == "-" ? await ctx.Input.ReadToEndAsync(ctx.Ct) : await File.ReadAllTextAsync(path, ctx.Ct);
            var kind = parse.GetValue(format)?.ToLowerInvariant() ?? (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? "csv" : path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ndjson", StringComparison.OrdinalIgnoreCase) ? "jsonl" : text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('[') ? "json" : "jsonl");
            var errors = new List<(int Line, string Message)>();
            var rows = Parse(text, kind, errors);
            if (rows.Count + errors.Count > TaskService.MaxBatchSize)
                throw new CliException($"At most {TaskService.MaxBatchSize} tasks per import");
            var project = await ctx.ProjectId();
            var types = await ctx.Get<ITaskTypeStorage>().GetAll(project, ctx.Ct);
            var statuses = await ctx.Get<IStatusStorage>().GetAll(project, ctx.Ct);
            var fields = await ctx.Get<FieldService>().GetAll(project, ctx.Ct);
            var linkTypes = await ctx.Get<LinkTypeService>().GetAll(project, ctx.Ct);
            var commands = new List<(int Line, CreateBatchTask Task)>();
            foreach (var row in rows)
            {
                try
                {
                    var d = row.Data;
                    var allowed = new[] { "title", "type", "status", "description", "series", "fields", "ref", "externalId", "links", "parent" };
                    var unknown = d.Select(x => x.Key).FirstOrDefault(x => !allowed.Contains(x, StringComparer.Ordinal));
                    if (unknown != null) throw new CliException($"Unsupported property '{unknown}'");
                    var title = String(d, "title") ?? throw new CliException("Missing title");
                    var type = String(d, "type") ?? throw new CliException("Missing type");
                    var typeId = Refs.Find(types, type, x => x.Id, x => x.Name, "task type");
                    var status = String(d, "status");
                    Guid? statusId = status == null ? null : Refs.Find(statuses, status, x => x.Id, x => x.Name, "status");
                    var series = Strings(d["series"], "series");
                    var seriesIds = series == null ? null : await SeriesCommands.FindDistinct(ctx, project, series);
                    TaskFieldChanges? changes = null;
                    if (d["fields"] is JsonObject fieldObject)
                        changes = new TaskFieldChanges { Values = fieldObject.Select(pair => new TaskFieldValueInput(Refs.Find(fields, pair.Key, x => x.Id, x => x.Name, "field"), Strings(pair.Value, $"fields.{pair.Key}") ?? [])).ToArray() };
                    else if (d["fields"] != null) throw new CliException("fields must be an object");
                    var links = new List<BatchTaskLink>();
                    if (d["links"] is JsonArray linkArray)
                        foreach (var node in linkArray)
                        {
                            if (node is not JsonObject link || link.Any(x => x.Key is not ("type" or "ref" or "direction"))) throw new CliException("links must contain objects with type, ref and optional direction");
                            var linkType = String(link, "type") ?? throw new CliException("Missing link type");
                            var target = String(link, "ref") ?? throw new CliException("Missing link ref");
                            var direction = String(link, "direction") switch { null or "outward" => LinkDirection.Outward, "inward" => LinkDirection.Inward, _ => throw new CliException("direction must be outward or inward") };
                            links.Add(new BatchTaskLink(Refs.Find(linkTypes, linkType, x => x.Id, x => x.Name, "link type"), target, direction));
                        }
                    else if (d["links"] != null) throw new CliException("links must be an array");
                    if (String(d, "parent") is { } parent)
                    {
                        var hierarchies = linkTypes.Where(x => x.Hierarchical).ToArray();
                        if (hierarchies.Length != 1) throw new CliException("parent requires exactly one hierarchical link type");
                        links.Add(new BatchTaskLink(hierarchies[0].Id, parent, LinkDirection.Inward));
                    }
                    commands.Add((row.Line, new CreateBatchTask(String(d, "ref"), new CreateTask(title, String(d, "description"), typeId, statusId, seriesIds, changes), links.ToArray(), String(d, "externalId"))));
                }
                catch (Exception e) when (e is CliException or TaskerValidationException)
                {
                    errors.Add((row.Line, e.Message));
                }
            }
            var tasks = new List<TaskItem>();
            var items = new JsonArray();
            if (parse.GetValue(cont) || errors.Count == 0)
            {
                var batch = await ctx.Get<TaskService>().ImportBatch(project, commands.Select(x => x.Task).ToArray(),
                    parse.GetValue(cont) ? BatchMode.Continue : BatchMode.Atomic, parse.GetValue(dry), ctx.Ct);
                foreach (var item in batch.Items)
                {
                    var line = commands[item.Index].Line;
                    if (item.Status == BatchItemStatus.Error) errors.Add((line, item.Error ?? "Invalid task"));
                    if (item.Status == BatchItemStatus.Created && item.Task != null) tasks.Add(item.Task);
                    items.Add(new JsonObject { ["line"] = line, ["status"] = item.Status.ToString().ToLowerInvariant(), ["task"] = item.Task == null ? null : ctx.ToNode(item.Task), ["error"] = item.Error });
                }
            }
            var result = new JsonObject { ["created"] = tasks.Count, ["dryRun"] = parse.GetValue(dry), ["tasks"] = ctx.ToNode(tasks.ToArray()), ["items"] = items, ["errors"] = new JsonArray(errors.OrderBy(x => x.Line).Select(x => (JsonNode)new JsonObject { ["line"] = x.Line, ["message"] = x.Message }).ToArray()) };
            ctx.Print(result, $"Created {tasks.Count}" + (parse.GetValue(dry) ? " (dry-run)" : "") + string.Concat(errors.OrderBy(x => x.Line).Select(x => $"\nLine {x.Line}: {x.Message}")));
            if (errors.Count > 0) ctx.ExitCode = 1;
        });
    }

    private static string? String(JsonObject obj, string key)
    {
        if (obj[key] == null) return null;
        if (obj[key] is JsonValue v && v.TryGetValue<string>(out var value)) return value;
        throw new CliException($"{key} must be a string");
    }

    private static string[]? Strings(JsonNode? node, string name)
    {
        if (node == null) return null;
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) return [s];
        if (node is JsonArray a && a.All(x => x is JsonValue value && value.TryGetValue<string>(out _)))
            return a.Select(x => x!.GetValue<string>()).ToArray();
        throw new CliException($"{name} must be a string or array of strings");
    }

    internal static List<Row> Parse(string text, string format, List<(int Line, string Message)> errors)
    {
        text = text.TrimStart('\uFEFF');
        try
        {
            if (format == "json")
            {
                if (JsonNode.Parse(text) is not JsonArray array) throw new CliException("JSON input must be an array");
                return array.Select((x, i) => new Row(i + 1, x as JsonObject ?? throw new CliException($"Item {i + 1} must be an object"))).ToList();
            }
            if (format == "jsonl")
            {
                var rows = new List<Row>();
                var lines = text.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    try
                    {
                        if (JsonNode.Parse(lines[i]) is JsonObject obj) rows.Add(new Row(i + 1, obj));
                        else errors.Add((i + 1, "Expected a JSON object"));
                    }
                    catch (JsonException e) { errors.Add((i + 1, $"Invalid JSON: {e.Message}")); }
                }
                return rows;
            }
            if (format == "csv") return Csv(text, errors);
            throw new CliException("Format must be json, jsonl or csv");
        }
        catch (JsonException e) { throw new CliException($"Invalid JSON: {e.Message}"); }
    }

    private static List<Row> Csv(string text, List<(int Line, string Message)> errors)
    {
        var records = new List<(int Line, List<string> Cells)>();
        var cells = new List<string>(); var cell = new StringBuilder();
        var quoted = false; var closed = false; var line = 1; var start = 1;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') { quoted = false; closed = true; }
                else { cell.Append(ch); if (ch == '\n') line++; }
            }
            else if (ch == '"' && cell.Length == 0 && !closed) quoted = true;
            else if (ch == ',' || ch == '\n' || ch == '\r')
            {
                cells.Add(cell.ToString()); cell.Clear(); closed = false;
                if (ch != ',') { records.Add((start, cells)); cells = []; if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; line++; start = line; }
            }
            else if (ch == '"' || closed) throw new CliException($"Line {line}: invalid CSV quoting");
            else cell.Append(ch);
        }
        if (quoted) throw new CliException($"Line {start}: unterminated CSV quote");
        if (cell.Length > 0 || cells.Count > 0 || closed) { cells.Add(cell.ToString()); records.Add((start, cells)); }
        if (records.Count == 0) return [];
        var headers = records[0].Cells;
        if (headers.Any(string.IsNullOrWhiteSpace) || headers.Distinct(StringComparer.Ordinal).Count() != headers.Count) throw new CliException("CSV headers must be non-empty and unique");
        var rows = new List<Row>();
        foreach (var r in records.Skip(1))
        {
            if (r.Cells.Count != headers.Count)
            {
                errors.Add((r.Line, $"Expected {headers.Count} CSV columns, got {r.Cells.Count}"));
                continue;
            }
            var data = new JsonObject();
            for (var i = 0; i < headers.Count; i++) if (r.Cells[i].Length > 0) data[headers[i]] = r.Cells[i];
            rows.Add(new Row(r.Line, data));
        }
        return rows;
    }
}
