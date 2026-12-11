using Microsoft.EntityFrameworkCore;
using RedFox.Data;

namespace RedFox.Services;

public static class ConversationIgnore
{
    public static async Task<IResult> Handle(int conversationId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        if (conversationId <= 0) return Results.NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ConversationMutationLock.TryAcquireAsync(db, cancellationToken))
            return Results.Conflict(new { message = "Another conversation update is running. Try again later." });
        // Update by identity even if already ignored: both calls return 204.
        var affected = await db.Conversations.Where(c => c.Id == conversationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IsIgnored, true), cancellationToken);
        if (affected == 0) return Results.NotFound();
        await transaction.CommitAsync(cancellationToken);
        return Results.NoContent();
    }
}
