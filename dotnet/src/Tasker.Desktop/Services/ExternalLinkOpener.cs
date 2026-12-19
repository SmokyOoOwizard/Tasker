using System.Diagnostics;
using System.Text;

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
            if (char.IsControl(character))
            {
                return false;
            }
        }

        var schemeSeparator = candidate.IndexOf(':');
        if (schemeSeparator <= 0)
        {
            return false;
        }

        var scheme = candidate[..schemeSeparator].ToLowerInvariant();
        if (scheme is not ("http" or "https" or "mailto"))
        {
            return false;
        }

        // Markdown permits literal spaces inside <...> destinations and non-ASCII
        // IRI characters. Canonicalise those before handing the URI to the OS.
        var normalized = PercentEncodeNonUriCharacters(candidate);
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var parsed) || !parsed.IsAbsoluteUri)
        {
            return false;
        }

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

    private static string PercentEncodeNonUriCharacters(string candidate)
    {
        const string allowedAscii = "-._~:/?#[]@!$&'()*+,;=%";
        var builder = new StringBuilder(candidate.Length);
        foreach (var rune in candidate.EnumerateRunes())
        {
            if (rune.IsAscii && (char.IsAsciiLetterOrDigit((char)rune.Value) ||
                allowedAscii.Contains((char)rune.Value)))
            {
                builder.Append((char)rune.Value);
                continue;
            }

            foreach (var value in Encoding.UTF8.GetBytes(rune.ToString()))
            {
                builder.Append('%');
                builder.Append(value.ToString("X2"));
            }
        }

        return builder.ToString();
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
