using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using RedFox.Security;

const string tenant = "11111111-1111-1111-1111-111111111111";
const string owner = "22222222-2222-2222-2222-222222222222";
const string client = "33333333-3333-3333-3333-333333333333";
var services = new ServiceCollection();
services.AddLogging();
services.AddAuthorization(options => options.AddPolicy(BlueFoxAccess.Policy, policy => policy
    .RequireAuthenticatedUser()
    .RequireAssertion(c => BlueFoxAccess.IsAllowed(c.User, tenant, owner, client))));
using var provider = services.BuildServiceProvider();
var authorization = provider.GetRequiredService<IAuthorizationService>();
var baseline = new Dictionary<string, string>
{
    ["tid"] = tenant, ["oid"] = owner, ["azp"] = client,
    ["ver"] = "2.0", ["scp"] = "other access_as_user"
};
var count = 0;
async Task Check(string name, Dictionary<string, string> claims, bool expected, bool authenticated = true)
{
    var user = new ClaimsPrincipal(new ClaimsIdentity(
        claims.Select(c => new Claim(c.Key, c.Value)), authenticated ? "synthetic" : null));
    var result = await authorization.AuthorizeAsync(user, null, BlueFoxAccess.Policy);
    if (result.Succeeded != expected) throw new Exception($"Failed: {name}");
    Console.WriteLine($"PASS {name}");
    count++;
}
await Check("owner through BlueFox with delegated scope", baseline, true);
await Check("unauthenticated identity", baseline, false, false);
foreach (var claim in baseline.Keys)
{
    var missing = new Dictionary<string, string>(baseline);
    missing.Remove(claim);
    await Check($"missing {claim}", missing, false);
    var wrong = new Dictionary<string, string>(baseline) { [claim] = "wrong" };
    await Check($"wrong {claim}", wrong, false);
}
await Check("scope substring rejected", new(baseline) { ["scp"] = "access_as_user_extra" }, false);
var v1 = new Dictionary<string, string>(baseline) { ["ver"] = "1.0", ["appid"] = client };
v1.Remove("azp");
await Check("v1 client claim", v1, true);
var mapped = new Dictionary<string, string>(v1);
foreach (var pair in new[] { ("tid", "tenantid"), ("oid", "objectidentifier"), ("scp", "scope") })
{
    mapped[$"http://schemas.microsoft.com/identity/claims/{pair.Item2}"] = mapped[pair.Item1];
    mapped.Remove(pair.Item1);
}
await Check("mapped Microsoft identity claims", mapped, true);
var principal = new ClaimsPrincipal(new ClaimsIdentity(baseline.Select(c => new Claim(c.Key, c.Value)), "synthetic"));
if (BlueFoxAccess.IsAllowed(principal, tenant, null, client)
    || BlueFoxAccess.IsAllowed(principal, tenant, owner, null))
    throw new Exception("Missing configuration must deny access");
Console.WriteLine($"{count} policy checks passed; missing configuration also denied.");

var corsBuilder = new Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder();
BlueFoxCors.Configure(corsBuilder);
var corsPolicy = corsBuilder.Build();
var cors = new Microsoft.AspNetCore.Cors.Infrastructure.CorsService(
    Microsoft.Extensions.Options.Options.Create(new Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions()),
    Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
foreach (var (origin, allowed) in new[]
{
    ("http://localhost:5173", true),
    ("https://agreeable-tree-0c916ce1e.4.azurestaticapps.net", true),
    ("https://untrusted.example", false),
    ("https://agreeable-tree-0c916ce1e.4.azurestaticapps.net.untrusted.example", false)
})
{
    var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
    http.Request.Method = "OPTIONS";
    http.Request.Headers.Origin = origin;
    http.Request.Headers.AccessControlRequestMethod = "GET";
    http.Request.Headers.AccessControlRequestHeaders = "authorization";
    var result = cors.EvaluatePolicy(http, corsPolicy);
    cors.ApplyResult(result, http.Response);
    if (result.IsOriginAllowed != allowed
        || (allowed && (http.Response.Headers.AccessControlAllowOrigin != origin
            || !result.AllowedHeaders.Contains("authorization"))))
        throw new Exception($"CORS preflight failed: {origin}");
    Console.WriteLine($"PASS CORS {origin}: allowed={allowed}");
}
