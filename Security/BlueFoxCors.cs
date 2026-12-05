using Microsoft.AspNetCore.Cors.Infrastructure;

namespace RedFox.Security;

public static class BlueFoxCors
{
    public const string Policy = "BlueFox";

    public static void Configure(CorsPolicyBuilder policy) => policy
        .WithOrigins(
            "http://localhost:5173",
            "https://agreeable-tree-0c916ce1e.4.azurestaticapps.net")
        .AllowAnyHeader()
        .AllowAnyMethod();
}
