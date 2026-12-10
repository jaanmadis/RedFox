namespace RedFox.Services;

public record MessagePosition(int Id, DateTime Timestamp, int? ConversationId);
public record ConversationGroup(int? ExistingConversationId, DateTime StartedAt, DateTime EndedAt, int[] MessageIds);
public record ConversationPlan(IReadOnlyList<ConversationGroup> Groups, int MessagesLeftUnassigned);

public static class ConversationPlanner
{
    public static readonly TimeSpan Gap = TimeSpan.FromHours(1);

    public static ConversationPlan Plan(IEnumerable<MessagePosition> messages)
    {
        var ordered = messages.OrderBy(m => m.Timestamp).ThenBy(m => m.Id).ToArray();
        var groups = new List<ConversationGroup>();
        var ambiguous = 0;
        var start = 0;
        while (start < ordered.Length)
        {
            var end = start + 1;
            while (end < ordered.Length && ordered[end].Timestamp - ordered[end - 1].Timestamp < Gap)
                end++;

            // Resolve the entire connected run before assigning anything: an unassigned
            // chain may bridge two existing conversations through several new messages.
            var ids = new List<int>();
            var existing = new HashSet<int>();
            for (var i = start; i < end; i++)
            {
                if (ordered[i].ConversationId is { } id) existing.Add(id);
                else ids.Add(ordered[i].Id);
            }
            if (existing.Count > 1) ambiguous += ids.Count;
            else if (ids.Count > 0)
                groups.Add(new(existing.Count == 1 ? existing.Single() : null,
                    ordered[start].Timestamp, ordered[end - 1].Timestamp, ids.ToArray()));
            start = end;
        }
        return new(groups, ambiguous);
    }
}
