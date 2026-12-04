using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Identity.Web;
using RedFox.Data;
using RedFox.Services;
using RedFox.Security;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddMicrosoftIdentityWebApi(builder.Configuration.GetSection("AzureAd"));
builder.Services.AddAuthorization(options => 
{
	options.FallbackPolicy = options.DefaultPolicy;
    options.AddPolicy(BlueFoxAccess.Policy, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => BlueFoxAccess.IsAllowed(
            context.User,
            builder.Configuration["AzureAd:TenantId"],
            builder.Configuration["BlueFoxAccess:UserObjectId"],
            builder.Configuration["BlueFoxAccess:ClientId"])));
});
builder.Services.AddDbContext<RedFoxDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddScoped<MessengerImporter>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("BlueFox", policy =>
    {
        policy
            .WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseCors("BlueFox");
app.UseAuthentication();
app.UseAuthorization();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors();
app.UseHttpsRedirection();

app.MapGet("/hello", () =>
{
    return new 
    { 
        Message = "Hello from RedFox",
        Time = DateTime.Now,
    };
}).AllowAnonymous();

app.MapGet("/hello2", async (RedFoxDbContext db) =>
{
	var messages = await db.Messages
        .OrderByDescending(m => m.Timestamp)
        .Take(2)
        .ToListAsync();

    return Results.Ok(messages);
}).RequireAuthorization(BlueFoxAccess.Policy);

app.MapPost("/upload", async (HttpRequest request, MessengerImporter importer) =>
{
    var form = await request.ReadFormAsync();
    var file = form.Files.FirstOrDefault();

    if (file == null)
    {
        return Results.BadRequest("No file uploaded.");
    }

    var imported = await importer.ImportAsync(file.OpenReadStream());

    return Results.Ok(new
    {
        Imported = imported,
        Time = DateTime.Now,
    });
});

app.Run();
