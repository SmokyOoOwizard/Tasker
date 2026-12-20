using Tasker.Configs;

namespace Tasker.Web.Configs.Tasker;

/// <summary>Вход на сервере.</summary>
public class AuthConfigs : AConfigs
{
    /// <summary>
    /// Секрет подписи JWT (HMAC-SHA256), не короче 32 байт. <c>TASKER_AUTH_CONFIGS_SIGNING_KEY</c> или <c>--jwtkey=...</c>.
    /// Не задан — генерируется при старте: токены перестают действовать
    /// после перезапуска сервера. В продакшене задавать обязательно.
    /// </summary>
    [ConfigAlias("jwtkey")]
    public string? SigningKey { get; set; }

    /// <summary>Срок жизни access-токена (JWT). <c>TASKER_AUTH_CONFIGS_ACCESS_TOKEN_LIFETIME</c>, формат <c>00:15:00</c>.</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Срок жизни refresh-токена. Каждый обмен выдаёт новый refresh-токен с новым сроком, поэтому
    /// активный пользователь не разлогинивается. <c>TASKER_AUTH_CONFIGS_REFRESH_TOKEN_LIFETIME</c>, формат <c>30.00:00:00</c>.
    /// </summary>
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);

    /// <summary>
    /// Сколько неудачных попыток входа или проверки текущего пароля допускается для одного пользователя за окно.
    /// <c>TASKER_AUTH_CONFIGS_LOGIN_ATTEMPT_LIMIT</c> или <c>--loginattempts=5</c>.
    /// </summary>
    [ConfigAlias("loginattempts")]
    public int LoginAttemptLimit { get; set; } = 5;

    /// <summary>
    /// Окно, за которое считаются неудачные попытки входа и проверки текущего пароля.
    /// <c>TASKER_AUTH_CONFIGS_LOGIN_ATTEMPT_WINDOW</c> или <c>--loginwindow=00:15:00</c>.
    /// </summary>
    [ConfigAlias("loginwindow")]
    public TimeSpan LoginAttemptWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Сколько всего неудачных попыток входа или проверки текущего пароля допускается с одного IP-адреса за окно.
    /// Больше лимита на пользователя, чтобы ошибки одного аккаунта не блокировали другой за тем же NAT.
    /// <c>TASKER_AUTH_CONFIGS_LOGIN_IP_ATTEMPT_LIMIT</c> или <c>--loginipattempts=50</c>.
    /// </summary>
    [ConfigAlias("loginipattempts")]
    public int LoginIpAttemptLimit { get; set; } = 50;
}
