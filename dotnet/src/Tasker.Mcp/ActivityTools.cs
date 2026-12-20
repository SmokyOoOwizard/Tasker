using System.Collections.Frozen;
using System.Reflection;
using ModelContextProtocol.Server;

namespace Tasker.Mcp;

/// <summary>
/// Explicit registry of mutating MCP calls. Names are stable protocol names, not method names or user input.
/// Add an entry whenever adding a mutating tool; the test verifies the registry against the tool attributes.
/// </summary>
internal static class ActivityTools
{
    internal static readonly FrozenSet<string> Mutations = new[]
    {
        "create_project", "update_project",
        "create_task", "create_tasks", "update_task", "delete_task", "move_task",
        "create_status", "update_status", "delete_status",
        "create_status_set", "update_status_set", "delete_status_set",
        "create_task_type", "update_task_type", "delete_task_type",
        "create_board", "update_board", "delete_board",
        "create_link_type", "update_link_type", "delete_link_type", "link_tasks", "unlink_tasks",
        "create_series", "update_series", "delete_series", "add_task_to_series", "remove_task_from_series", "renumber_task",
        "create_field", "update_field", "delete_field", "create_enum", "update_enum", "delete_enum",
        "add_task_comment", "update_task_comment", "delete_task_comment", "lock_entity", "unlock_entity"
    }.ToFrozenSet(StringComparer.Ordinal);

    internal static (string[] Missing, string[] Stale) Validate()
    {
        var actual = typeof(McpRegistration).Assembly.GetTypes()
            .Where(t => t.IsDefined(typeof(McpServerToolTypeAttribute), false))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
            .Where(a => a is not null && a.ReadOnly != true)
            .Select(a => a!.Name!)
            .ToHashSet(StringComparer.Ordinal);
        return (actual.Except(Mutations).Order().ToArray(), Mutations.Except(actual).Order().ToArray());
    }
}
