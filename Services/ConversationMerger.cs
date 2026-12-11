using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record MergeConversationRequest(int SecondaryConversationId);
public record ConversationMergeResponse(ConversationSummary Conversation, int AbsorbedConversationId,
    int MergedMessageCount, int? NextConversationId);
public record ConversationBounds(DateTime StartedAt, DateTime EndedAt);

public static class ConversationMerger
{
    public static IQueryable<ConversationSummary> SummaryQuery(RedFoxDbContext db, int primaryId) =>
        ConversationReader.Query(db.Conversations.AsNoTracking().Where(c => c.Id == primaryId),
            db.Messages.AsNoTracking());

    public static ConversationBounds CombinedBounds(Conversation primary, Conversation secondary) =>
        new(primary.StartedAt < secondary.StartedAt ? primary.StartedAt : secondary.StartedAt,
            primary.EndedAt > secondary.EndedAt ? primary.EndedAt : secondary.EndedAt);

    public static string? ConflictReason(Conversation primary, Conversation secondary, int? nextVisibleId)
    {
        if (primary.IsIgnored || secondary.IsIgnored) return "Ignored conversations cannot be merged.";
        return nextVisibleId == secondary.Id ? null
            : "The secondary is no longer the primary's next visible conversation. Refresh before merging.";
    }

    public static async Task<IResult> Handle(int primaryId, MergeConversationRequest request,
        RedFoxDbContext db, CancellationToken cancellationToken)
    {
        var secondaryId = request.SecondaryConversationId;
        if (primaryId <= 0 || secondaryId <= 0 || primaryId == secondaryId)
            return Results.Problem(statusCode: 400, title: "Invalid merge",
                detail: "Primary and secondary IDs must be positive and different.");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ConversationMutationLock.TryAcquireAsync(db, cancellationToken))
            return Results.Conflict(new { message = "Another conversation update is running. Try again later." });
        // Stabilize adjacency and message assignments, including against imports/older API instances.
        await ConversationMutationLock.LockTablesAsync(db, cancellationToken);

        var targets = await db.Conversations.AsNoTracking()
            .Where(c => c.Id == primaryId || c.Id == secondaryId).ToDictionaryAsync(c => c.Id, cancellationToken);
        if (!targets.TryGetValue(primaryId, out var primary) || !targets.TryGetValue(secondaryId, out var secondary))
            return Results.NotFound(new { message = "One or both conversations no longer exist." });
        var position = await ConversationMessageReader.PositionQuery(db.Conversations.AsNoTracking(), primaryId)
            .SingleAsync(cancellationToken);
        var conflict = ConflictReason(primary, secondary, position.NextConversationId);
        if (conflict is not null) return Results.Conflict(new { message = conflict });

        var bounds = CombinedBounds(primary, secondary);
        var moved = await db.Messages.Where(m => m.ConversationId == secondaryId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.ConversationId, (int?)primaryId), cancellationToken);
        var updated = await db.Conversations.Where(c => c.Id == primaryId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.StartedAt, bounds.StartedAt)
                .SetProperty(c => c.EndedAt, bounds.EndedAt), cancellationToken);
        // Copy the union before deleting secondary; its old assignments cascade on deletion.
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO ""ConversationTags"" (""ConversationId"", ""TagId"")
            SELECT {primaryId}, ""TagId"" FROM ""ConversationTags"" WHERE ""ConversationId"" = {secondaryId}
            ON CONFLICT (""ConversationId"", ""TagId"") DO NOTHING", cancellationToken);
        var deleted = await db.Conversations.Where(c => c.Id == secondaryId).ExecuteDeleteAsync(cancellationToken);
        if (updated != 1 || deleted != 1) throw new InvalidOperationException("Merge targets changed during the transaction.");

        var summary = await SummaryQuery(db, primaryId).SingleAsync(cancellationToken);
        var next = await ConversationMessageReader.PositionQuery(db.Conversations.AsNoTracking(), primaryId)
            .SingleAsync(cancellationToken);
        var response = new ConversationMergeResponse(summary, secondaryId, moved, next.NextConversationId);
        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(response);
    }
}
