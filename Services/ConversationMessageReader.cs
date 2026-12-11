using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record ConversationMessagesResponse(int ConversationId, IReadOnlyList<MessageItem> Messages, int? NextConversationId)
{
    public bool IsIgnored { get; init; }
}
public record ConversationMessagePosition(int ConversationId, int? NextConversationId)
{
    public bool IsIgnored { get; init; }
}

public static class ConversationMessageReader
{
    public static IQueryable<ConversationMessagePosition> PositionQuery(IQueryable<Conversation> conversations, int conversationId) =>
        conversations.Where(c => c.Id == conversationId)
            .Select(c => new ConversationMessagePosition(c.Id,
                conversations.Where(next => !next.IsIgnored && (next.StartedAt > c.StartedAt
                    || (next.StartedAt == c.StartedAt && next.Id > c.Id)))
                    .OrderBy(next => next.StartedAt).ThenBy(next => next.Id)
                    .Select(next => (int?)next.Id).FirstOrDefault()) { IsIgnored = c.IsIgnored });

    public static IQueryable<MessageItem> Query(IQueryable<Message> messages, int conversationId) =>
        messages.Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.Timestamp).ThenBy(m => m.Id)
            .Select(m => new MessageItem(m.Id, m.SenderName, m.Text, m.Timestamp, m.Type, m.IsUnsent));

    public static async Task<IResult> Handle(int conversationId, RedFoxDbContext db, CancellationToken cancellationToken)
    {
        if (conversationId <= 0) return Results.NotFound();
        var position = await PositionQuery(db.Conversations.AsNoTracking(), conversationId)
            .SingleOrDefaultAsync(cancellationToken);
        if (position is null) return Results.NotFound();

        var messages = await Query(db.Messages.AsNoTracking(), conversationId).ToListAsync(cancellationToken);
        return Results.Ok(new ConversationMessagesResponse(conversationId, messages, position.NextConversationId)
        {
            IsIgnored = position.IsIgnored
        });
    }
}
