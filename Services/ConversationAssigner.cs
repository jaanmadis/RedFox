using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record AssignmentResult(int MessagesAssigned, int ConversationsCreated, int MessagesLeftUnassigned);
public sealed class AssignmentInProgressException : Exception;

public class ConversationAssigner(RedFoxDbContext db)
{
    // A transaction-level PostgreSQL lock shared by every API instance.
    public const long LockKey = 7349561201;

    public async Task<AssignmentResult> AssignAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var acquired = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({LockKey}) AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (!acquired) throw new AssignmentInProgressException();

        // Prevent an import or another writer from changing neighbors during planning.
        // These locks release on commit/rollback. Reads remain available.
        await db.Database.ExecuteSqlRawAsync(
            "LOCK TABLE \"Messages\", \"Conversations\" IN SHARE ROW EXCLUSIVE MODE", cancellationToken);
        var positions = await db.Messages.AsNoTracking()
            .Select(m => new MessagePosition(m.Id, m.Timestamp, m.ConversationId))
            .ToListAsync(cancellationToken);
        var plan = ConversationPlanner.Plan(positions);
        var existingIds = plan.Groups.Where(g => g.ExistingConversationId.HasValue)
            .Select(g => g.ExistingConversationId!.Value).Distinct().ToArray();
        var existing = await db.Conversations.Where(c => existingIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var assignments = new List<(int MessageId, Conversation Conversation)>();
        var created = 0;
        foreach (var group in plan.Groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Conversation conversation;
            if (group.ExistingConversationId is { } id)
            {
                conversation = existing[id];
                // Never shrink existing boundaries, including any manually curated range.
                if (group.StartedAt < conversation.StartedAt) conversation.StartedAt = group.StartedAt;
                if (group.EndedAt > conversation.EndedAt) conversation.EndedAt = group.EndedAt;
            }
            else
            {
                conversation = new() { StartedAt = group.StartedAt, EndedAt = group.EndedAt };
                db.Conversations.Add(conversation);
                created++;
            }
            assignments.AddRange(group.MessageIds.Select(id => (id, conversation)));
        }
        await db.SaveChangesAsync(cancellationToken);
        var assigned = 0;
        foreach (var batch in assignments.Chunk(2000))
        {
            object[] parameters =
            [
                new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = batch.Select(a => a.MessageId).ToArray() },
                new NpgsqlParameter("conversations", NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = batch.Select(a => a.Conversation.Id).ToArray() }
            ];
            assigned += await db.Database.ExecuteSqlRawAsync("""
                UPDATE "Messages" AS m SET "ConversationId" = a.conversation
                FROM unnest(@ids, @conversations) AS a(id, conversation)
                WHERE m."Id" = a.id AND m."ConversationId" IS NULL
                """, parameters, cancellationToken);
        }
        if (assigned != assignments.Count) throw new InvalidOperationException("Message assignments changed during grouping.");
        await transaction.CommitAsync(cancellationToken);
        return new(assigned, created, plan.MessagesLeftUnassigned);
    }
}
