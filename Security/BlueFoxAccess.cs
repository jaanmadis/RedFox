using System.Security.Claims;

namespace RedFox.Security;

// These checks supplement JWT validation; never call them instead of validating a token.
public static class BlueFoxAccess
{
    public const string Policy = "BlueFoxOwner";

    public static bool IsAllowed(ClaimsPrincipal user, string? tenantId, string? userId, string? clientId)
    {
        if (user.Identity?.IsAuthenticated != true)
            return false;

        string? Claim(string raw, string? mapped = null) =>
            user.FindFirst(raw)?.Value ?? (mapped is null ? null : user.FindFirst(mapped)?.Value);

        static bool Matches(string? actual, string? expected) =>
            Guid.TryParse(actual, out var a) && Guid.TryParse(expected, out var e)
            && e != Guid.Empty && a == e;

        var client = Claim("ver") switch
        {
            "2.0" => Claim("azp"),
            "1.0" => Claim("appid"),
            _ => null
        };
        var scopes = Claim("scp", "http://schemas.microsoft.com/identity/claims/scope");

        return Matches(Claim("tid", "http://schemas.microsoft.com/identity/claims/tenantid"), tenantId)
            && Matches(Claim("oid", "http://schemas.microsoft.com/identity/claims/objectidentifier"), userId)
            && Matches(client, clientId)
            && scopes?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains("access_as_user", StringComparer.Ordinal) == true;
    }
}
