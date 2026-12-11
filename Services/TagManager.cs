using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record CreateTagRequest(string? Name);
public record TagItem(int Id, string Name);

public static class TagManager
{
    public static (string Name, string NormalizedName)? Normalize(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return null;
        var normalized = name.ToUpperInvariant();
        return name.Length <= 100 && normalized.Length <= 100 ? (name, normalized) : null;
    }

    public static IQueryable<TagItem> Query(RedFoxDbContext db, int? conversationId = null) =>
        db.Tags.AsNoTracking()
            .Where(t => conversationId == null || db.ConversationTags.Any(ct => ct.TagId == t.Id && ct.ConversationId == conversationId))
            .OrderBy(t => t.NormalizedName).ThenBy(t => t.Id).Select(t => new TagItem(t.Id, t.Name));

    public static async Task<IResult> List(RedFoxDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await Query(db).ToListAsync(cancellationToken));

    public static async Task<IResult> Get(int tagId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        var tag = await db.Tags.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tagId, cancellationToken);
        return tag is null ? Results.NotFound() : Results.Ok(new TagItem(tag.Id, tag.Name));
    }

    public static async Task<IResult> ListForConversation(int conversationId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        if (conversationId <= 0 || !await db.Conversations.AnyAsync(c => c.Id == conversationId, cancellationToken))
            return Results.NotFound();
        return Results.Ok(await Query(db, conversationId).ToListAsync(cancellationToken));
    }

    // Coordinate tag writes with merge/ignore/assignment across API instances.
    private static async Task<IResult> Mutate(RedFoxDbContext db, CancellationToken token, Func<Task<IResult>> action)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!await ConversationMutationLock.TryAcquireAsync(db, token))
            return Results.Conflict(new { message = "Another conversation update is running. Try again later." });
        var result = await action();
        await transaction.CommitAsync(token);
        return result;
    }

    public static Task<IResult> Create(CreateTagRequest request, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        var valid = Normalize(request.Name);
        if (valid is null) return Task.FromResult<IResult>(Results.BadRequest(new { message = "Tag name must contain 1 to 100 characters after trimming." }));
        var (name, normalized) = valid.Value;
        return Mutate(db, cancellationToken, async () =>
        {
            if (await db.Tags.AnyAsync(t => t.NormalizedName == normalized, cancellationToken))
                return Results.Conflict(new { message = "A tag with this name already exists." });
            var tag = new Tag { Name = name, NormalizedName = normalized };
            db.Tags.Add(tag);
            await db.SaveChangesAsync(cancellationToken);
            return Results.Created($"/tags/{tag.Id}", new TagItem(tag.Id, tag.Name));
        });
    }

    public static Task<IResult> Delete(int tagId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        if (tagId <= 0) return Task.FromResult<IResult>(Results.NotFound());
        return Mutate(db, cancellationToken, async () =>
            await db.Tags.Where(t => t.Id == tagId).ExecuteDeleteAsync(cancellationToken) == 0
                ? Results.NotFound() : Results.NoContent());
    }

    public static Task<IResult> Assign(int conversationId, int tagId, RedFoxDbContext db, CancellationToken cancellationToken) =>
        SetAssignment(conversationId, tagId, true, db, cancellationToken);

    public static Task<IResult> Remove(int conversationId, int tagId, RedFoxDbContext db, CancellationToken cancellationToken) =>
        SetAssignment(conversationId, tagId, false, db, cancellationToken);

    private static Task<IResult> SetAssignment(int conversationId, int tagId, bool assigned, RedFoxDbContext db, CancellationToken token)
    {
        if (conversationId <= 0 || tagId <= 0) return Task.FromResult<IResult>(Results.NotFound());
        return Mutate(db, token, async () =>
        {
            if (!await db.Conversations.AnyAsync(c => c.Id == conversationId, token)
                || !await db.Tags.AnyAsync(t => t.Id == tagId, token)) return Results.NotFound();
            var query = db.ConversationTags.Where(ct => ct.ConversationId == conversationId && ct.TagId == tagId);
            if (assigned)
            {
                if (!await query.AnyAsync(token))
                {
                    db.ConversationTags.Add(new() { ConversationId = conversationId, TagId = tagId });
                    await db.SaveChangesAsync(token);
                }
            }
            else await query.ExecuteDeleteAsync(token);
            return Results.NoContent();
        });
    }
}
