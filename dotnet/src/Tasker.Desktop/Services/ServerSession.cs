using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tasker.Desktop.Models;

namespace Tasker.Desktop.Services;

public enum ServerSessionState
{
    SignedOut,

    Ready,

    Expired,

    Offline,
}

public enum ServerAuthOutcome
{
    Success,

    InvalidCredentials,

    RegistrationClosed,

    InvalidInput,

    Offline,

    Failed,
}

public sealed record ServerAuthResult(ServerAuthOutcome Outcome, ServerProfile? Profile = null, string? Message = null);

public sealed record ServerHealthResult(bool IsReachable, bool IsTaskerServer, string? Mode, string? Error);

public sealed record ServerAuthSession(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    ServerAuthUser? User);

public sealed record ServerAuthUser(string Id, string Username, string? Email, bool IsAdmin);

/// <summary>
/// Session of one remote Tasker server. Holds the access token in memory, persists only the
/// refresh token in <see cref="IServerTokenStore"/>, and exposes the auth endpoints of the
/// server API (login/register/refresh/logout) plus the anonymous health check.
/// </summary>
public sealed class TaskerServerSession : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan AccessTokenMargin = TimeSpan.FromSeconds(30);

    private readonly IServerTokenStore _tokens;
    private readonly Func<HttpMessageHandler> _handlerFactory;
    private readonly HttpClient _authHttp;
    private readonly HttpClient _probeHttp;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private HttpClient? _apiHttp;
    private HttpClient? _streamHttp;
    private ServerProfile _profile;
    private string? _accessToken;
    private DateTimeOffset _accessExpiresAt;

    public TaskerServerSession(
        ServerProfile profile,
        IServerTokenStore tokens,
        Func<HttpMessageHandler>? handlerFactory = null)
    {
        _profile = profile;
        _tokens = tokens;
        _handlerFactory = handlerFactory ?? (() => new HttpClientHandler());
        _authHttp = CreatePlainClient();
        _probeHttp = CreatePlainClient();
        State = tokens.LoadRefreshToken(profile.Id) is null
            ? ServerSessionState.SignedOut
            : ServerSessionState.Expired;
    }

    public ServerProfile Profile => _profile;

    public ServerSessionState State { get; private set; }

    public string WorkspaceKey => ServerKeys.KeyFor(_profile.Id);

    public bool HasStoredSession => _tokens.LoadRefreshToken(_profile.Id) is not null;

    public event Action? Changed;

    /// <summary>Updates the non-secret metadata of the same server (name, account) in place.</summary>
    public bool UpdateProfile(ServerProfile profile)
    {
        if (!string.Equals(_profile.Url, profile.Url, StringComparison.Ordinal))
        {
            return false;
        }

        _profile = profile;
        return true;
    }

    public async Task<ServerAuthResult> SignInAsync(
        string login,
        string password,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _authHttp.PostAsync(
                "api/auth/login",
                JsonBody(new { login, password }),
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new ServerAuthResult(ServerAuthOutcome.InvalidCredentials);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new ServerAuthResult(ServerAuthOutcome.Failed, null, await ReadErrorAsync(response, cancellationToken)
                    .ConfigureAwait(false));
            }

            var session = await ReadSessionAsync(response, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return new ServerAuthResult(ServerAuthOutcome.Failed);
            }

            ApplySession(session);
            State = ServerSessionState.Ready;
            _profile = _profile with
            {
                Login = login.Trim(),
                Email = session.User?.Email ?? _profile.Email,
                UserId = session.User?.Id ?? _profile.UserId,
                IsAdmin = session.User?.IsAdmin ?? _profile.IsAdmin,
            };
            RaiseChanged();
            return new ServerAuthResult(ServerAuthOutcome.Success, _profile);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsNetworkFailure(exception))
        {
            State = ServerSessionState.Offline;
            RaiseChanged();
            return new ServerAuthResult(ServerAuthOutcome.Offline, null, exception.Message);
        }
    }

    public async Task<ServerAuthResult> RegisterAsync(
        string username,
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _authHttp.PostAsync(
                "api/auth/register",
                JsonBody(new { username, email, password }),
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new ServerAuthResult(ServerAuthOutcome.InvalidCredentials);
            }

            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
                var outcome = error is not null &&
                              error.Contains("registration", StringComparison.OrdinalIgnoreCase) &&
                              error.Contains("closed", StringComparison.OrdinalIgnoreCase)
                    ? ServerAuthOutcome.RegistrationClosed
                    : response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity
                        ? ServerAuthOutcome.InvalidInput
                        : ServerAuthOutcome.Failed;
                return new ServerAuthResult(outcome, null, error);
            }

            var session = await ReadSessionAsync(response, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                return new ServerAuthResult(ServerAuthOutcome.Failed);
            }

            ApplySession(session);
            State = ServerSessionState.Ready;
            _profile = _profile with
            {
                Login = string.IsNullOrWhiteSpace(username) ? _profile.Login : username.Trim(),
                Email = string.IsNullOrWhiteSpace(email) ? _profile.Email : email.Trim(),
                UserId = session.User?.Id ?? _profile.UserId,
                IsAdmin = session.User?.IsAdmin ?? _profile.IsAdmin,
            };
            RaiseChanged();
            return new ServerAuthResult(ServerAuthOutcome.Success, _profile);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsNetworkFailure(exception))
        {
            State = ServerSessionState.Offline;
            RaiseChanged();
            return new ServerAuthResult(ServerAuthOutcome.Offline, null, exception.Message);
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        var refreshToken = _tokens.LoadRefreshToken(_profile.Id);
        if (!string.IsNullOrEmpty(refreshToken))
        {
            try
            {
                using var _ = await _authHttp.PostAsync(
                    "api/auth/logout",
                    JsonBody(new { refreshToken }),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (IsNetworkFailure(exception))
            {
            }
        }

        ClearSession();
        State = ServerSessionState.SignedOut;
        RaiseChanged();
    }

    /// <summary>
    /// Restores a session from the stored refresh token (called on the first request of a tab).
    /// </summary>
    public async Task<bool> EnsureSessionAsync(CancellationToken cancellationToken = default)
    {
        if (State == ServerSessionState.Ready && HasFreshAccessToken)
        {
            return true;
        }

        if (!HasStoredSession)
        {
            _accessToken = null;
            if (State != ServerSessionState.Expired)
            {
                State = ServerSessionState.SignedOut;
            }

            return false;
        }

        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (State == ServerSessionState.Ready && HasFreshAccessToken)
            {
                return true;
            }

            return await RefreshCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (HasFreshAccessToken)
        {
            return _accessToken;
        }

        return await EnsureSessionAsync(cancellationToken).ConfigureAwait(false) ? _accessToken : null;
    }

    /// <summary>Forces a refresh after the API returned 401 for <paramref name="rejectedToken"/>.</summary>
    public async Task<string?> RefreshAfterUnauthorizedAsync(
        string? rejectedToken,
        CancellationToken cancellationToken = default)
    {
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (HasFreshAccessToken &&
                !string.IsNullOrEmpty(_accessToken) &&
                !string.Equals(_accessToken, rejectedToken, StringComparison.Ordinal))
            {
                return _accessToken;
            }

            return await RefreshCoreAsync(cancellationToken).ConfigureAwait(false) ? _accessToken : null;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public Task<ServerHealthResult> ProbeHealthAsync(CancellationToken cancellationToken = default) =>
        ProbeHealthAsync(_probeHttp, cancellationToken);

    public static async Task<ServerHealthResult> ProbeHealthAsync(
        string baseUrl,
        CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        return await ProbeHealthAsync(http, Combine(baseUrl, "api/health"), cancellationToken).ConfigureAwait(false);
    }

    private static Task<ServerHealthResult> ProbeHealthAsync(
        HttpClient http,
        CancellationToken cancellationToken) => ProbeHealthAsync(http, "api/health", cancellationToken);

    private static async Task<ServerHealthResult> ProbeHealthAsync(
        HttpClient http,
        string url,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new ServerHealthResult(false, false, null, $"HTTP {(int)response.StatusCode}");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var mode = root.TryGetProperty("mode", out var modeElement) ? modeElement.GetString() : null;
            var status = root.TryGetProperty("status", out var statusElement) ? statusElement.GetString() : null;
            var isServer = string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase) &&
                           string.Equals(mode, "Server", StringComparison.OrdinalIgnoreCase);
            return new ServerHealthResult(true, isServer, mode, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsNetworkFailure(exception))
        {
            return new ServerHealthResult(false, false, null, exception.Message);
        }
    }

    public async Task<bool?> GetRegistrationOpenAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _probeHttp.PostAsync(
                "api/graphql",
                JsonBody(new { query = "query { registration { open } }" }),
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("data", out var data) &&
                data.TryGetProperty("registration", out var registration) &&
                registration.TryGetProperty("open", out var open) &&
                open.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return open.GetBoolean();
            }

            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsNetworkFailure(exception) || exception is JsonException)
        {
            return null;
        }
    }

    public void MarkExpired()
    {
        if (State == ServerSessionState.Expired)
        {
            return;
        }

        _accessToken = null;
        State = ServerSessionState.Expired;
        RaiseChanged();
    }

    public void MarkOffline()
    {
        if (State == ServerSessionState.Offline)
        {
            return;
        }

        State = ServerSessionState.Offline;
        RaiseChanged();
    }

    public void MarkReady()
    {
        if (State == ServerSessionState.Ready)
        {
            return;
        }

        State = ServerSessionState.Ready;
        RaiseChanged();
    }

    /// <summary>The server answered a health probe: clear the stale offline marker.</summary>
    public void MarkReachable()
    {
        if (State != ServerSessionState.Offline)
        {
            return;
        }

        State = HasStoredSession ? ServerSessionState.Expired : ServerSessionState.SignedOut;
        RaiseChanged();
    }

    /// <summary>Creates a server-mode client for the shared Tasker daemon client implementation.</summary>
    public TaskerDaemonClient CreateClient()
    {
        _apiHttp ??= new HttpClient(new ServerAuthHandler(this, _handlerFactory()))
        {
            BaseAddress = BaseUri(_profile.Url),
            Timeout = TimeSpan.FromSeconds(20),
        };
        _streamHttp ??= new HttpClient(new ServerAuthHandler(this, _handlerFactory()))
        {
            BaseAddress = BaseUri(_profile.Url),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new TaskerDaemonClient(_apiHttp, string.Empty, _streamHttp);
    }

    public async ValueTask DisposeAsync()
    {
        _apiHttp?.Dispose();
        _streamHttp?.Dispose();
        _authHttp.Dispose();
        _probeHttp.Dispose();
        _refreshGate.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private async Task<bool> RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var refreshToken = _tokens.LoadRefreshToken(_profile.Id);
        if (string.IsNullOrEmpty(refreshToken))
        {
            _accessToken = null;
            State = ServerSessionState.SignedOut;
            RaiseChanged();
            return false;
        }

        try
        {
            using var response = await _authHttp.PostAsync(
                "api/auth/refresh",
                JsonBody(new { refreshToken }),
                cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _accessToken = null;
                _tokens.RemoveRefreshToken(_profile.Id);
                State = ServerSessionState.Expired;
                RaiseChanged();
                return false;
            }

            if (!response.IsSuccessStatusCode)
            {
                State = ServerSessionState.Offline;
                RaiseChanged();
                return false;
            }

            var session = await ReadSessionAsync(response, cancellationToken).ConfigureAwait(false);
            if (session is null)
            {
                _accessToken = null;
                State = ServerSessionState.Expired;
                RaiseChanged();
                return false;
            }

            ApplySession(session);
            State = ServerSessionState.Ready;
            RaiseChanged();
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsNetworkFailure(exception))
        {
            // Keep the refresh token: the server may simply be unreachable right now.
            State = ServerSessionState.Offline;
            RaiseChanged();
            return false;
        }
    }

    private void ApplySession(ServerAuthSession session)
    {
        _accessToken = session.AccessToken;
        _accessExpiresAt = session.AccessTokenExpiresAt;
        if (!string.IsNullOrEmpty(session.RefreshToken))
        {
            _tokens.SaveRefreshToken(_profile.Id, session.RefreshToken);
        }
    }

    private void ClearSession()
    {
        _accessToken = null;
        _accessExpiresAt = default;
        _tokens.RemoveRefreshToken(_profile.Id);
    }

    private bool HasFreshAccessToken =>
        !string.IsNullOrEmpty(_accessToken) &&
        DateTimeOffset.UtcNow + AccessTokenMargin < _accessExpiresAt;

    private void RaiseChanged() => Changed?.Invoke();

    private HttpClient CreatePlainClient()
    {
        return new HttpClient(_handlerFactory(), disposeHandler: true)
        {
            BaseAddress = BaseUri(_profile.Url),
            Timeout = TimeSpan.FromSeconds(15),
        };
    }

    private static Uri BaseUri(string url)
    {
        var normalized = ServerAddress.Normalize(url) ?? url.TrimEnd('/');
        return new Uri(normalized.TrimEnd('/') + "/");
    }

    private static string Combine(string baseUrl, string relative)
    {
        var normalized = ServerAddress.Normalize(baseUrl) ?? baseUrl.TrimEnd('/');
        return normalized.TrimEnd('/') + "/" + relative;
    }

    private static StringContent JsonBody(object value) =>
        new(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json");

    private static async Task<ServerAuthSession?> ReadSessionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<ServerAuthSession>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<string?> ReadErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var error = root.TryGetProperty("error", out var errorElement) ? errorElement.GetString() : null;
            var code = root.TryGetProperty("code", out var codeElement) ? codeElement.GetString() : null;
            if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(error))
            {
                return $"{error} ({code})";
            }

            return error ?? code ?? text;
        }
        catch (JsonException)
        {
            return text;
        }
    }

    private static bool IsNetworkFailure(Exception exception) =>
        exception is HttpRequestException
            or TaskCanceledException
            or IOException
            or System.Net.Sockets.SocketException
            or TimeoutException;
}

/// <summary>Strips the local /w/{key} workspace prefix and adds the bearer access token.</summary>
internal sealed class ServerAuthHandler : DelegatingHandler
{
    private readonly TaskerServerSession _session;

    public ServerAuthHandler(TaskerServerSession session, HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        _session = session;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } requestUri)
        {
            request.RequestUri = ServerRequestPaths.Rewrite(requestUri);
        }

        request.Headers.Remove(TaskerDaemonClient.ControlHeader);

        byte[]? body = null;
        if (request.Content is not null)
        {
            body = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var replacement = new ByteArrayContent(body);
            CopyContentHeaders(request.Content, replacement);
            request.Content = replacement;
        }

        var token = await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        SetAuthorization(request, token);
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        var refreshed = await _session.RefreshAfterUnauthorizedAsync(token, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(refreshed))
        {
            return response;
        }

        response.Dispose();
        using var retry = new HttpRequestMessage(request.Method, request.RequestUri);
        if (body is not null)
        {
            var content = new ByteArrayContent(body);
            CopyContentHeaders(request.Content!, content);
            retry.Content = content;
        }

        foreach (var header in request.Headers)
        {
            if (!string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                retry.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        SetAuthorization(retry, refreshed);
        return await base.SendAsync(retry, cancellationToken).ConfigureAwait(false);
    }

    private static void SetAuthorization(HttpRequestMessage request, string? token)
    {
        request.Headers.Authorization = string.IsNullOrEmpty(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token);
    }

    private static void CopyContentHeaders(HttpContent source, HttpContent target)
    {
        foreach (var header in source.Headers)
        {
            target.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
    }
}

internal static class ServerRequestPaths
{
    /// <summary>Removes the <c>/w/{key}</c> prefix from a server request path.</summary>
    public static Uri Rewrite(Uri uri)
    {
        var path = uri.AbsolutePath;
        const string marker = "/w/";
        var start = path.IndexOf(marker, StringComparison.Ordinal);
        if (start >= 0)
        {
            var keyEnd = path.IndexOf('/', start + marker.Length);
            if (keyEnd > 0)
            {
                path = path[..start] + path[keyEnd..];
            }
        }

        var builder = new UriBuilder(uri) { Path = path };
        return builder.Uri;
    }
}
