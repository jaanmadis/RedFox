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
    options.AddPolicy(BlueFoxCors.Policy, BlueFoxCors.Configure);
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
builder.Services.AddScoped<MessageReader>();
builder.Services.AddScoped<ConversationAssigner>();

var app = builder.Build();

app.UseCors(BlueFoxCors.Policy);
app.UseAuthentication();
app.UseAuthorization();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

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

app.MapGet("/messages", MessageReader.Handle)
    .RequireAuthorization(BlueFoxAccess.Policy);

app.MapGet("/tags", TagManager.List).RequireAuthorization(BlueFoxAccess.Policy);
app.MapGet("/tags/{tagId:int}", TagManager.Get).RequireAuthorization(BlueFoxAccess.Policy);
app.MapPost("/tags", TagManager.Create).RequireAuthorization(BlueFoxAccess.Policy);
app.MapDelete("/tags/{tagId:int}", TagManager.Delete).RequireAuthorization(BlueFoxAccess.Policy);
app.MapGet("/conversations/{conversationId:int}/tags", TagManager.ListForConversation).RequireAuthorization(BlueFoxAccess.Policy);
app.MapPut("/conversations/{conversationId:int}/tags/{tagId:int}", TagManager.Assign).RequireAuthorization(BlueFoxAccess.Policy);
app.MapDelete("/conversations/{conversationId:int}/tags/{tagId:int}", TagManager.Remove).RequireAuthorization(BlueFoxAccess.Policy);

app.MapGet("/conversations", ConversationReader.Handle)
    .RequireAuthorization(BlueFoxAccess.Policy);

app.MapPut("/conversations/{conversationId:int}/ignore", ConversationIgnore.Handle)
    .RequireAuthorization(BlueFoxAccess.Policy);

app.MapPost("/conversations/{primaryId:int}/merge", ConversationMerger.Handle)
    .RequireAuthorization(BlueFoxAccess.Policy);

app.MapGet("/conversations/{conversationId:int}/messages", ConversationMessageReader.Handle)
    .RequireAuthorization(BlueFoxAccess.Policy);

app.MapPost("/conversations/assign", async (ConversationAssigner assigner, CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await assigner.AssignAsync(cancellationToken));
    }
    catch (AssignmentInProgressException)
    {
        return Results.Conflict(new { message = "Another conversation update is running. Try again later." });
    }
}).RequireAuthorization(BlueFoxAccess.Policy);

app.MapPost("/upload", async (HttpRequest request, MessengerImporter importer, CancellationToken cancellationToken) =>
{
    try
    {
        if (!request.HasFormContentType)
            return Results.BadRequest("Expected a multipart form containing a JSON file.");
        var form = await request.ReadFormAsync(cancellationToken);
        var file = form.Files.FirstOrDefault();

        if (file == null)
        {
            return Results.BadRequest("No file uploaded.");
        }

        await using var stream = file.OpenReadStream();
        var result = await importer.ImportAsync(stream, cancellationToken);

        return Results.Ok(new
        {
            result.Imported,
            result.DuplicatesSkipped,
            result.NonTextSkipped,
            Time = DateTime.Now,
        });
    }
    catch (InvalidDataException ex)
    {
        return Results.Problem(statusCode: 400, title: "Invalid upload", detail: ex.Message);
    }
}).RequireAuthorization(BlueFoxAccess.Policy);

app.Run();
