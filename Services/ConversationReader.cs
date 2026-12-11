using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record ConversationSummary(int Id, DateTime StartedAt, DateTime EndedAt, int MessageCount);

public static class ConversationReader
{
    public static IQueryable<ConversationSummary> Query(IQueryable<Conversation> conversations, IQueryable<Message> messages) =>
        conversations.Where(c => !c.IsIgnored).OrderBy(c => c.StartedAt).ThenBy(c => c.Id)
            .Select(c => new ConversationSummary(c.Id, c.StartedAt, c.EndedAt,
                messages.Count(m => m.ConversationId == c.Id)));

    public static async Task<IResult> Handle(RedFoxDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await Query(db.Conversations.AsNoTracking(), db.Messages.AsNoTracking()).ToListAsync(cancellationToken));
}
