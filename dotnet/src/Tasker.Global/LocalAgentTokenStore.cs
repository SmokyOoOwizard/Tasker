using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tasker.Core;
using Tasker.Core.Agents;
using Tasker.Core.IO;

namespace Tasker.Global;

/// <summary>
/// Локальные токены агентов для демона MCP (<c>tasker-mcpd</c>): их выдаёт пользователь
/// (<c>tasker agent connect</c> или кнопка «Подключить» в интерфейсе), демон проверяет их по заголовку
/// <c>X-Tasker-Agent-Token</c>. Файл лежит в каталоге данных Tasker (<c>mcp/agent-tokens.json</c>), а не в
/// <c>.tasker</c> рабочей области: секрет не попадает в git вместе с папкой, а токен привязан к провайдеру.
/// <para>
/// Хранится только SHA-256 значения (как у серверных токенов): показанное один раз значение восстановить нельзя.
/// Нет токена — значение не принимается; повторная выдача даёт ещё один токен, прежние продолжают работать до отзыва.
/// </para>
/// </summary>
public sealed class LocalAgentTokenStore(string? directory = null) : ILocalAgentTokens
{
    public const string TokenPrefix = "tskl_";
    public const string DefaultName = "MCP";
    private const int MaxNameLength = 100;

    // LastUsedAt обновляется не чаще раза в минуту — чтобы каждый вызов MCP не был записью файла.
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private static readonly JsonSerializerOptions Json = new(TaskerJson.Options) { WriteIndented = true };

    private readonly string _directory = directory ?? AppDirectories.Data;

    public string FilePath => Path.Combine(_directory, "mcp", "agent-tokens.json");

    private string LockPath => Path.Combine(_directory, "mcp", "agent-tokens.lock");

    /// <summary>Токены агента в провайдере, новые первыми.</summary>
    public IReadOnlyList<LocalAgentToken> List(string providerId, Guid agentId) =>
        Load().Tokens
            .Where(x => x.ProviderId == providerId && x.AgentId == agentId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(ToToken)
            .ToArray();

    /// <summary>Выпускает новый токен. Значение показывается только здесь; в файле остаётся его хэш.</summary>
    /// <param name="name">Для людей; пустое имя — <see cref="DefaultName"/>.</param>
    public async Task<IssuedLocalAgentToken> Create(
        string providerId, Guid agentId, string? name = null, DateTimeOffset? expiresAt = null, CancellationToken ct = default)
    {
        name = ValidateName(name);
        var now = DateTimeOffset.UtcNow;
        if (expiresAt is { } expires && expires <= now)
            throw TaskerErrors.AgentExpiresAtPast();

        var value = TokenPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        var token = new LocalAgentToken
        {
            Id = Guid.NewGuid(),
            ProviderId = providerId,
            AgentId = agentId,
            Name = name,
            Prefix = value[..(TokenPrefix.Length + 8)],
            CreatedAt = now,
            ExpiresAt = expiresAt
        };
        var record = new StoredToken
        {
            Id = token.Id,
            ProviderId = token.ProviderId,
            AgentId = token.AgentId,
            Name = token.Name,
            Prefix = token.Prefix,
            Hash = AgentService.Hash(value),
            CreatedAt = token.CreatedAt,
            ExpiresAt = token.ExpiresAt
        };

        await FileLock.Run(LockPath, () =>
        {
            var file = Load();
            file.Tokens.Add(record);
            Write(file);
            return Task.CompletedTask;
        }, ct);

        return new IssuedLocalAgentToken(token, value);
    }

    /// <returns>false — такого токена у агента в провайдере нет или он уже отозван.</returns>
    public async Task<bool> Revoke(string providerId, Guid agentId, Guid tokenId, CancellationToken ct = default)
    {
        var revoked = false;
        var now = DateTimeOffset.UtcNow;
        await FileLock.Run(LockPath, () =>
        {
            var file = Load();
            var token = file.Tokens.FirstOrDefault(x =>
                x.Id == tokenId && x.ProviderId == providerId && x.AgentId == agentId && x.RevokedAt == null);
            if (token == null)
                return Task.CompletedTask;

            token.RevokedAt = now;
            Write(file);
            revoked = true;
            return Task.CompletedTask;
        }, ct);
        return revoked;
    }

    /// <inheritdoc />
    public async Task<bool> Verify(string providerId, Guid agentId, string value, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(TokenPrefix, StringComparison.Ordinal))
            return false;

        var hash = AgentService.Hash(value);
        var now = DateTimeOffset.UtcNow;
        var valid = false;
        await FileLock.Run(LockPath, () =>
        {
            var file = Load();
            var token = file.Tokens.FirstOrDefault(x =>
                x.ProviderId == providerId && x.AgentId == agentId && string.Equals(x.Hash, hash, StringComparison.Ordinal));
            if (token == null || token.RevokedAt != null || token.ExpiresAt <= now)
                return Task.CompletedTask;

            valid = true;
            if (token.LastUsedAt == null || now - token.LastUsedAt >= TouchInterval)
            {
                token.LastUsedAt = now;
                Write(file);
            }
            return Task.CompletedTask;
        }, ct);

        return valid;
    }

    private TokenFile Load()
    {
        string text;
        try
        {
            text = AtomicFile.ReadAllTextSync(FilePath);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new TokenFile();
        }

        try
        {
            return JsonSerializer.Deserialize<TokenFile>(text, Json) ?? new TokenFile();
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException($"Cannot read {FilePath}: {e.Message}. Fix or delete the file", e);
        }
    }

    private void Write(TokenFile file)
    {
        var path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = JsonSerializer.Serialize(file, Json) + "\n";
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        AtomicFile.Move(temp, path, overwrite: true);
    }

    private static LocalAgentToken ToToken(StoredToken token) => new()
    {
        Id = token.Id,
        ProviderId = token.ProviderId,
        AgentId = token.AgentId,
        Name = token.Name,
        Prefix = token.Prefix,
        CreatedAt = token.CreatedAt,
        ExpiresAt = token.ExpiresAt,
        LastUsedAt = token.LastUsedAt,
        RevokedAt = token.RevokedAt
    };

    private static string ValidateName(string? name)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim();
        if (trimmed.Length > MaxNameLength)
            throw TaskerErrors.TooLong(ErrorField.TokenName, MaxNameLength, $"Token name must be at most {MaxNameLength} characters");
        return trimmed;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Содержимое <c>agent-tokens.json</c>.</summary>
    private sealed class TokenFile
    {
        public int Version { get; set; } = 1;
        public List<StoredToken> Tokens { get; set; } = [];
    }

    /// <summary>Токен в файле: значение не хранится, только его хэш.</summary>
    private sealed class StoredToken
    {
        public Guid Id { get; set; }
        public string ProviderId { get; set; } = "";
        public Guid AgentId { get; set; }
        public string Name { get; set; } = "";
        public string Prefix { get; set; } = "";
        public string Hash { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
        public DateTimeOffset? LastUsedAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
    }
}
