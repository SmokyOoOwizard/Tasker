using System.Diagnostics;

namespace Tasker.Desktop.Services;

public interface IExternalLinkOpener
{
    void Open(Uri uri);
}

/// <summary>
/// Single gate for URLs coming from task Markdown. Only absolute http, https and mailto
/// links are allowed: file:, cmd:, javascript: and arbitrary custom schemes are rejected.
/// </summary>
public static class ExternalLinkPolicy
{
    public static bool TryCreateAllowedUri(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var candidate = value.Trim();
        foreach (var character in candidate)
        {
            if (char.IsControl(character) || char.IsWhiteSpace(character))
            {
                return false;
            }
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) || !parsed.IsAbsoluteUri)
        {
            return false;
        }

        var scheme = parsed.Scheme.ToLowerInvariant();
        switch (scheme)
        {
            case "http":
            case "https":
                if (!candidate.StartsWith(scheme + "://", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(parsed.Host))
                {
                    return false;
                }

                break;
            case "mailto":
                if (!candidate.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                    candidate.Length <= "mailto:".Length)
                {
                    return false;
                }

                break;
            default:
                return false;
        }

        uri = parsed;
        return true;
    }

    public static bool IsAllowedUri(Uri? uri)
    {
        return uri is { IsAbsoluteUri: true } &&
            TryCreateAllowedUri(uri.OriginalString, out var verified) &&
            string.Equals(verified.AbsoluteUri, uri.AbsoluteUri, StringComparison.Ordinal);
    }
}

/// <summary>
/// Opens an already validated absolute URI with the operating system's default handler.
/// </summary>
public sealed class SystemExternalLinkOpener : IExternalLinkOpener
{
    public static SystemExternalLinkOpener Instance { get; } = new();

    public void Open(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!ExternalLinkPolicy.IsAllowedUri(uri))
        {
            throw new ArgumentException(
                "Only absolute http, https and mailto links can be opened.",
                nameof(uri));
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true,
        });
    }
}
