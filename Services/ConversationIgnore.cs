using Microsoft.EntityFrameworkCore;
using RedFox.Data;

namespace RedFox.Services;

public static class ConversationIgnore
{
    public static async Task<IResult> Handle(int conversationId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        if (conversationId <= 0) return Results.NotFound();
        // Update by identity even if already ignored: both calls return 204.
        var affected = await db.Conversations.Where(c => c.Id == conversationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IsIgnored, true), cancellationToken);
        return affected == 0 ? Results.NotFound() : Results.NoContent();
    }
}
