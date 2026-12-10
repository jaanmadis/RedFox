using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public static class ConversationMessageReader
{
    public static IQueryable<MessageItem> Query(IQueryable<Message> messages, int conversationId) =>
        messages.Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.Timestamp).ThenBy(m => m.Id)
            .Select(m => new MessageItem(m.Id, m.SenderName, m.Text, m.Timestamp, m.Type, m.IsUnsent));

    public static async Task<IResult> Handle(int conversationId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        if (conversationId <= 0 || !await db.Conversations.AsNoTracking()
            .AnyAsync(c => c.Id == conversationId, cancellationToken))
            return Results.NotFound();

        return Results.Ok(await Query(db.Messages.AsNoTracking(), conversationId).ToListAsync(cancellationToken));
    }
}
