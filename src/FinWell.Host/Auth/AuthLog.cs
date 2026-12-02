using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FinWell.Host.Auth;

/// <summary>
/// Structured authentication failure logs. Never logs tokens, cookies, emails or financial data:
/// only the failure category, exception type, path and non-secret token metadata (issuer, audience, kid, expiry).
/// </summary>
internal static partial class AuthLog
{
    private const string Category = "FinWell.Auth";

    public static void Failed(HttpContext ctx, Exception exception)
    {
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Category);
        var reason = exception switch
        {
            SecurityTokenExpiredException => "expired",
            SecurityTokenNotYetValidException => "not_yet_valid",
            SecurityTokenInvalidAudienceException => "invalid_audience",
            SecurityTokenInvalidIssuerException => "invalid_issuer",
            SecurityTokenSignatureKeyNotFoundException => "signing_key_not_found",
            SecurityTokenInvalidSignatureException => "invalid_signature",
            SecurityTokenMalformedException => "malformed",
            SecurityTokenNoExpirationException => "no_expiration",
            InvalidOperationException e when e.Message.Contains("IDX20803", StringComparison.Ordinal) => "jwks_unavailable",
            _ => "other",
        };
        var (issuer, audience, kid, expires) = Describe(ctx);
        LogFailure(logger, reason, exception.GetType().Name, ctx.Request.Path.Value ?? "", issuer, audience, kid, expires);
    }

    public static void NotOwner(HttpContext ctx)
    {
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Category);
        LogNotOwner(logger, ctx.Request.Path.Value ?? "");
    }

    /// <summary>Reads only non-secret header fields of the (already rejected) token; never the token itself.</summary>
    private static (string Issuer, string Audience, string Kid, string Expires) Describe(HttpContext ctx)
    {
        var raw = ctx.Request.Headers["Cf-Access-Jwt-Assertion"].FirstOrDefault() ?? ctx.Request.Cookies["CF_Authorization"];
        try
        {
            if (raw is null) return ("-", "-", "-", "-");
            var jwt = new JsonWebToken(raw);
            return (jwt.Issuer, string.Join(",", jwt.Audiences), jwt.Kid ?? "-", jwt.ValidTo.ToString("O"));
        }
        catch (ArgumentException)
        {
            return ("unreadable", "unreadable", "unreadable", "unreadable");
        }
    }

    [LoggerMessage(EventId = 4010, Level = LogLevel.Warning,
        Message = "Access JWT rejected: {Reason} ({ExceptionType}) path={Path} iss={TokenIssuer} aud={TokenAudience} kid={TokenKid} exp={TokenExpires}")]
    private static partial void LogFailure(ILogger logger, string reason, string exceptionType, string path, string tokenIssuer, string tokenAudience, string tokenKid, string tokenExpires);

    [LoggerMessage(EventId = 4030, Level = LogLevel.Warning, Message = "Authenticated identity is not the configured owner; request refused. path={Path}")]
    private static partial void LogNotOwner(ILogger logger, string path);
}
