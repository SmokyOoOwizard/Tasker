using System.Text.Json;

namespace Tasker.Desktop.Services;

/// <summary>Parses GraphQL SSE "next" payloads of subscription WorkspaceChanges.</summary>
public static class WorkspaceChangeMessageParser
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool TryParse(string data, out TaskerWorkspaceChange? change)
    {
        change = null;
        if (string.IsNullOrWhiteSpace(data))
        {
            return false;
        }

        ChangesEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<ChangesEnvelope>(data, JsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        var payload = envelope?.Data?.WorkspaceChanges;
        if (payload is null || string.IsNullOrWhiteSpace(payload.Entity))
        {
            return false;
        }

        change = new TaskerWorkspaceChange(
            payload.Entity,
            payload.ProjectId,
            payload.Id,
            payload.Author is null || string.IsNullOrWhiteSpace(payload.Author.Key)
                ? null
                : new TaskerChangeAuthor(payload.Author.Key, payload.Author.Name ?? string.Empty));
        return true;
    }

    private sealed record ChangesEnvelope(ChangesData? Data);

    private sealed record ChangesData(WorkspaceChangePayload? WorkspaceChanges);

    private sealed record WorkspaceChangePayload(
        string? Entity,
        Guid? ProjectId,
        Guid? Id,
        ChangeAuthorPayload? Author);

    private sealed record ChangeAuthorPayload(string? Key, string? Name);
}
