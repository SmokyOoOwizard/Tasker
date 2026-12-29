namespace Tasker.Desktop.Models;

public enum SourceTabKind
{
    Local,
    Server,
}

/// <summary>
/// One Tasker server the user has added. Secrets (refresh tokens) are never stored here:
/// they live in the separate protected token store (<see cref="Services.IServerTokenStore"/>).
/// </summary>
public sealed record ServerProfile
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    /// <summary>The login used last time (username or email).</summary>
    public string? Login { get; init; }

    public string? Email { get; init; }

    public string? UserId { get; init; }

    public bool IsAdmin { get; init; }
}

/// <summary>An open source tab persisted in desktop.json: a local folder or a server.</summary>
public sealed record SourceTabState
{
    public string Id { get; init; } = string.Empty;

    public SourceTabKind Kind { get; init; }

    public string Title { get; init; } = string.Empty;

    public string? LocalPath { get; init; }

    public string? ServerId { get; init; }
}

/// <summary>Stable synthetic keys for server-backed sources.</summary>
public static class ServerKeys
{
    public const string Prefix = "srv://";

    public static string KeyFor(string serverId) => Prefix + serverId;

    public static bool TryParse(string? value, out string serverId)
    {
        serverId = string.Empty;
        if (string.IsNullOrWhiteSpace(value) ||
            !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var id = value[Prefix.Length..];
        if (id.Length == 0 || id.Contains('/', StringComparison.Ordinal))
        {
            return false;
        }

        serverId = id;
        return true;
    }

    public static bool IsServerKey(string? value) => TryParse(value, out _);
}

/// <summary>Normalizes user-entered server addresses and rejects anything that is not http(s).</summary>
public static class ServerAddress
{
    public static string? Normalize(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var value = address.Trim();
        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        var builder = new UriBuilder(uri)
        {
            Query = string.Empty,
            Fragment = string.Empty,
        };
        var normalized = builder.Uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return normalized;
    }

    public static string? DisplayHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
    }
}
