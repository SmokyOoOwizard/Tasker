namespace Tasker.Web;

/// <summary>
/// Runtime switch for the optional web interface of the local MCP daemon.
/// The daemon updates it from <c>mcp.serveWeb</c> in settings.json and from the settings watcher.
/// </summary>
public sealed class LocalWebUiState
{
    private volatile bool _enabled = true;

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }
}
