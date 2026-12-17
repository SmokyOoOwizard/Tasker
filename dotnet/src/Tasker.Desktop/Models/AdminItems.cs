namespace Tasker.Desktop.Models;

/// <summary>One choice of the "valid for" menu when issuing an agent token.</summary>
public sealed record AdminTokenLifetimeOption(string Label, int? Days);
