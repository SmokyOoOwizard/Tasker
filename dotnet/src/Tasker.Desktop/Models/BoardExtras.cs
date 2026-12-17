using System.Windows.Input;

namespace Tasker.Desktop.Models;

/// <summary>A task of the board's status sets that no column currently shows.</summary>
public sealed record BoardOutsideTaskItem(
    Guid TaskId,
    string Reference,
    string Title,
    string StatusText,
    ICommand? OpenCommand = null);
