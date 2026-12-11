using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record ConversationSummary(int Id, DateTime StartedAt, DateTime EndedAt, int MessageCount);
public record ConversationWithTags(int Id, DateTime StartedAt, DateTime EndedAt, int MessageCount,
    IReadOnlyList<TagItem> Tags);
public record ConversationTagRow(int ConversationId, int TagId, string Name);

public static class ConversationReader
{
    public static IQueryable<ConversationSummary> Query(IQueryable<Conversation> conversations, IQueryable<Message> messages) =>
        conversations.Where(c => !c.IsIgnored).OrderBy(c => c.StartedAt).ThenBy(c => c.Id)
            .Select(c => new ConversationSummary(c.Id, c.StartedAt, c.EndedAt,
                messages.Count(m => m.ConversationId == c.Id)));

    public static IQueryable<ConversationTagRow> TagRowsQuery(IQueryable<Conversation> conversations,
        IQueryable<ConversationTag> assignments, IQueryable<Tag> tags) =>
        from conversation in conversations
        where !conversation.IsIgnored
        join assignment in assignments on conversation.Id equals assignment.ConversationId
        join tag in tags on assignment.TagId equals tag.Id
        orderby tag.NormalizedName, tag.Id
        select new ConversationTagRow(conversation.Id, tag.Id, tag.Name);

    public static IReadOnlyList<ConversationWithTags> WithTags(IEnumerable<ConversationSummary> conversations,
        IEnumerable<ConversationTagRow> tagRows)
    {
        var tags = tagRows.ToLookup(row => row.ConversationId, row => new TagItem(row.TagId, row.Name));
        return conversations.Select(c => new ConversationWithTags(c.Id, c.StartedAt, c.EndedAt,
            c.MessageCount, tags[c.Id].ToArray())).ToArray();
    }

    public static async Task<IResult> Handle(RedFoxDbContext db, CancellationToken cancellationToken)
    {
        var conversations = await Query(db.Conversations.AsNoTracking(), db.Messages.AsNoTracking())
            .ToListAsync(cancellationToken);
        // One bulk tag query for the entire list, never one query per conversation.
        var tags = conversations.Count == 0 ? [] : await TagRowsQuery(db.Conversations.AsNoTracking(),
            db.ConversationTags.AsNoTracking(), db.Tags.AsNoTracking()).ToListAsync(cancellationToken);
        return Results.Ok(WithTags(conversations, tags));
    }
}
