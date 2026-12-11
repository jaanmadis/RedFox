using Microsoft.EntityFrameworkCore;
using Npgsql;
using RedFox.Data;
using RedFox.Models;
using RedFox.Services;

var checks = 0;
void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
MessagePosition M(int id, double minutes, int? conversation = null) => new(id, time.AddMinutes(minutes), conversation);
ConversationPlan Plan(params MessagePosition[] messages) => ConversationPlanner.Plan(messages);
var empty = Plan();
Check(empty.Groups.Count == 0 && empty.MessagesLeftUnassigned == 0, "empty stream");
var single = Plan(M(1, 0));
Check(single.Groups.Count == 1 && single.Groups[0].ExistingConversationId is null && single.Groups[0].StartedAt == single.Groups[0].EndedAt, "single message creates episode");
Check(Plan(M(1, 0), M(2, 59.999)).Groups.Count == 1, "below one hour joins");
Check(Plan(M(1, 0), M(2, 60)).Groups.Count == 2, "exactly one hour splits");
Check(Plan(M(1, 0), M(2, 61)).Groups.Count == 2, "above one hour splits");
var longRun = Plan(M(1, 0), M(2, 45), M(3, 90), M(4, 135));
Check(longRun.Groups.Count == 1 && longRun.Groups[0].EndedAt == time.AddMinutes(135), "consecutive gaps allow multi-hour episode");
var ties = Plan(M(3, 0), M(1, 0), M(2, 0));
Check(ties.Groups.Single().MessageIds.SequenceEqual(new[] { 1, 2, 3 }), "equal timestamps ordered by id");
Check(Plan(M(1, 0, 10), M(2, 10)).Groups.Single().ExistingConversationId == 10, "append to existing conversation");
Check(Plan(M(1, -10), M(2, 0, 10)).Groups.Single().ExistingConversationId == 10, "prepend before existing conversation");
var inside = Plan(M(1, 0, 10), M(2, 10), M(3, 20, 10));
Check(inside.Groups.Single().ExistingConversationId == 10 && inside.Groups.Single().MessageIds.SequenceEqual(new[] { 2 }), "fill inside same conversation without reassigning anchors");
var bridge = Plan(M(1, 0, 10), M(2, 30), M(3, 60), M(4, 90, 20));
Check(bridge.Groups.Count == 0 && bridge.MessagesLeftUnassigned == 2, "entire chain bridging existing conversations stays unassigned");
Check(Plan(M(1, 0, 10), M(2, 15, 10)).Groups.Count == 0, "already assigned stream unchanged");
Check(Plan(M(1, 0, 10), M(2, 60)).Groups.Single().ExistingConversationId is null, "exact-hour distance from existing starts new");
var separated = Plan(M(1, 0, 10), M(2, 30), M(3, 60, 20), M(4, 200));
Check(separated.Groups.Count == 1 && separated.Groups[0].MessageIds.SequenceEqual(new[] { 4 }) && separated.MessagesLeftUnassigned == 1, "ambiguity does not block separate new episode");
var rerunInput = longRun.Groups.SelectMany((g, index) => g.MessageIds.Select(id => new MessagePosition(id,
    new[] { time, time.AddMinutes(45), time.AddMinutes(90), time.AddMinutes(135) }[id - 1], index + 1)));
Check(ConversationPlanner.Plan(rerunInput).Groups.Count == 0, "planner repeat run is no-op");
Check(Plan(M(1, 0, 10), M(2, 10), M(3, 200), M(4, 210, 10)).Groups.All(g => g.ExistingConversationId == 10), "disconnected pieces preserve existing identity");
Check(Plan(M(3, 0, 20), M(2, 0), M(1, 0, 10)).MessagesLeftUnassigned == 1, "same-timestamp anchors still detect ambiguity");

var summaries = ConversationReader.Query(new[] {
    new Conversation { Id = 3, StartedAt = time.AddHours(1), EndedAt = time.AddHours(2) },
    new Conversation { Id = 2, StartedAt = time, EndedAt = time.AddMinutes(30) },
    new Conversation { Id = 1, StartedAt = time, EndedAt = time }
}.AsQueryable(), new[] {
    new Message { Id = 1, ConversationId = 2 }, new Message { Id = 2, ConversationId = 2 },
    new Message { Id = 3, ConversationId = 3 }, new Message { Id = 4 }
}.AsQueryable()).ToArray();
Check(summaries.Select(c => c.Id).SequenceEqual(new[] { 1, 2, 3 }), "summaries oldest first with ID tie-break");
Check(summaries.Select(c => c.MessageCount).SequenceEqual(new[] { 0, 2, 1 }), "counts exclude unassigned and include empty conversations");
Check(summaries[1].StartedAt == time && summaries[1].EndedAt == time.AddMinutes(30), "summary timestamps preserved");
Check(!ConversationReader.Query(Array.Empty<Conversation>().AsQueryable(), Array.Empty<Message>().AsQueryable()).Any(), "empty summary list");
using (var sqlDb = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options))
{
    var sql = ConversationReader.Query(sqlDb.Conversations, sqlDb.Messages).ToQueryString();
    Check(sql.Contains("count(*)") && sql.Contains("ORDER BY") && !sql.Contains("LIMIT"), "PostgreSQL translates counts and ordering without pagination");
}

var tagConversations = new[] {
    new Conversation { Id = 1, StartedAt = time }, new Conversation { Id = 2, StartedAt = time },
    new Conversation { Id = 3, IsIgnored = true }
}.AsQueryable();
var catalog = new[] { new Tag { Id = 8, Name = "Work", NormalizedName = "WORK" },
    new Tag { Id = 4, Name = "Personal", NormalizedName = "PERSONAL" } }.AsQueryable();
var assignments = new[] { new ConversationTag { ConversationId = 1, TagId = 8 },
    new ConversationTag { ConversationId = 1, TagId = 4 }, new ConversationTag { ConversationId = 3, TagId = 8 } }.AsQueryable();
var tagRows = ConversationReader.TagRowsQuery(tagConversations, assignments, catalog).ToArray();
var tagged = ConversationReader.WithTags(ConversationReader.Query(tagConversations, Array.Empty<Message>().AsQueryable()), tagRows);
Check(tagged.Select(c => c.Id).SequenceEqual(new[] { 1, 2 }), "tagged summaries preserve order and ignored exclusion");
Check(tagged[0].Tags.Select(t => t.Id).SequenceEqual(new[] { 4, 8 }), "tags ordered by normalized name, with ID/name only");
Check(tagged[1].Tags.Count == 0, "untagged conversation has empty array");
Check(tagRows.All(t => t.ConversationId != 3), "bulk tags exclude ignored conversations");
Check(ConversationReader.WithTags(Array.Empty<ConversationSummary>(), tagRows).Count == 0, "empty tagged list");
var taggedJson = System.Text.Json.JsonSerializer.Serialize(tagged,
    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
using (var json = System.Text.Json.JsonDocument.Parse(taggedJson))
    Check(json.RootElement[0].GetProperty("tags")[0].GetProperty("name").GetString() == "Personal"
        && json.RootElement[1].GetProperty("tags").GetArrayLength() == 0
        && json.RootElement[0].GetProperty("messageCount").GetInt32() == 0, "tagged response JSON preserves fields and empty arrays");
using (var sqlDb = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options))
{
    var sql = ConversationReader.TagRowsQuery(sqlDb.Conversations, sqlDb.ConversationTags, sqlDb.Tags).ToQueryString();
    Check(sql.Contains("INNER JOIN") && sql.Contains("IsIgnored") && sql.Contains("ORDER BY")
        && !sql.Contains("LIMIT"), "bulk tag join translates with filtering and ordering, without per-conversation queries");
}

var positions = new[] {
    new Conversation { Id = 80, StartedAt = time },
    new Conversation { Id = 3, StartedAt = time.AddHours(1) },
    new Conversation { Id = 9, StartedAt = time.AddHours(1) },
    new Conversation { Id = 1, StartedAt = time.AddHours(2) }
}.AsQueryable();
Check(ConversationMessageReader.PositionQuery(positions, 80).Single().NextConversationId == 3, "next conversation is chronological, not ID plus one");
Check(ConversationMessageReader.PositionQuery(positions, 3).Single().NextConversationId == 9, "next uses ID tie-break for equal start times");
Check(ConversationMessageReader.PositionQuery(positions, 9).Single().NextConversationId == 1, "next advances past same-time group");
Check(ConversationMessageReader.PositionQuery(positions, 1).Single().NextConversationId is null, "last conversation returns null next ID");
Check(!ConversationMessageReader.PositionQuery(positions, 99).Any(), "missing conversation has no position");
Check(ConversationMessageReader.PositionQuery(new[] { new Conversation { Id = 5, StartedAt = time } }.AsQueryable(), 5).Single().NextConversationId is null, "only conversation returns null next ID");
var chain = new List<int>();
int? current = 80;
while (current is { } id) {
    chain.Add(id);
    current = ConversationMessageReader.PositionQuery(positions, id).Single().NextConversationId;
    if (chain.Count > 4) throw new Exception("Next conversation chain contains a cycle");
}
Check(chain.SequenceEqual(new[] { 80, 3, 9, 1 }), "successive calls traverse the complete next-next-next chain");
var envelopeJson = System.Text.Json.JsonSerializer.Serialize(
    new ConversationMessagesResponse(1, Array.Empty<MessageItem>(), null),
    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
using (var json = System.Text.Json.JsonDocument.Parse(envelopeJson))
    Check(json.RootElement.GetProperty("conversationId").GetInt32() == 1
        && json.RootElement.GetProperty("messages").GetArrayLength() == 0
        && json.RootElement.GetProperty("nextConversationId").ValueKind == System.Text.Json.JsonValueKind.Null,
        "response serializes camelCase envelope and explicit null next ID");
var detailRows = new[] {
    new Message { Id = 3, Timestamp = time.AddMinutes(1), ConversationId = 10, SenderName = "B", Text = "Later", Type = "Generic", IsUnsent = true },
    new Message { Id = 2, Timestamp = time, ConversationId = 10, SenderName = "A", Text = "Second", Type = "Generic" },
    new Message { Id = 1, Timestamp = time, ConversationId = 10, SenderName = "A", Text = "First", Type = "Generic" },
    new Message { Id = 4, Timestamp = time, ConversationId = 20 },
    new Message { Id = 5, Timestamp = time }
};
var detail = ConversationMessageReader.Query(detailRows.AsQueryable(), 10).ToArray();
Check(detail.Select(m => m.Id).SequenceEqual(new[] { 1, 2, 3 }), "conversation messages chronological with ID tie-break, excludes other/unassigned rows");
Check(detail[2] == new MessageItem(3, "B", "Later", time.AddMinutes(1), "Generic", true), "conversation messages reuse complete MessageItem DTO");
Check(!ConversationMessageReader.Query(detailRows.AsQueryable(), 99).Any(), "conversation message empty query");
Check(ConversationMessageReader.Query(Enumerable.Range(1, 250).Select(id => new Message { Id = id, Timestamp = time, ConversationId = 10 }).AsQueryable(), 10).Count() == 250,
    "conversation messages are not capped by the paginated messages API limit");
using (var sqlDb = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options))
{
    var sql = ConversationMessageReader.Query(sqlDb.Messages.AsNoTracking(), 10).ToQueryString();
    Check(sql.Contains("WHERE") && sql.Contains("ConversationId") && sql.Contains("ORDER BY") && !sql.Contains("LIMIT")
        && !sql.Contains("Fingerprint") && !sql.Contains("ReactionsJson"), "PostgreSQL filters/projects/orders conversation messages without pagination");
    var invalid = await ConversationMessageReader.Handle(0, sqlDb, CancellationToken.None);
    Check(invalid is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 404 }, "nonpositive conversation ID returns 404 without querying database");
    var positionSql = ConversationMessageReader.PositionQuery(sqlDb.Conversations.AsNoTracking(), 10).ToQueryString();
    Check(positionSql.Contains("ORDER BY") && positionSql.Contains("LIMIT 1"), "PostgreSQL computes next ID server-side without loading all conversations");
}

var ignoredPositions = new[] {
    new Conversation { Id = 40, StartedAt = time },
    new Conversation { Id = 2, StartedAt = time.AddHours(1), IsIgnored = true },
    new Conversation { Id = 5, StartedAt = time.AddHours(1), IsIgnored = true },
    new Conversation { Id = 9, StartedAt = time.AddHours(1) },
    new Conversation { Id = 1, StartedAt = time.AddHours(2), IsIgnored = true }
}.AsQueryable();
Check(ConversationReader.Query(ignoredPositions, Array.Empty<Message>().AsQueryable()).Select(c => c.Id).SequenceEqual(new[] { 40, 9 }), "conversation list hides ignored rows without changing order");
Check(ConversationMessageReader.PositionQuery(ignoredPositions, 40).Single().NextConversationId == 9, "next skips multiple ignored rows and respects timestamp ties");
Check(ConversationMessageReader.PositionQuery(ignoredPositions, 9).Single().NextConversationId is null, "next is null when remaining rows are ignored");
var ignoredPosition = ConversationMessageReader.PositionQuery(ignoredPositions, 2).Single();
Check(ignoredPosition.IsIgnored && ignoredPosition.NextConversationId == 9, "ignored conversation remains directly accessible and can find visible next");
Check(ConversationMessageReader.PositionQuery(ignoredPositions, 1).Single().NextConversationId is null, "last ignored conversation remains directly accessible");
Check(!ConversationReader.Query(ignoredPositions.Where(c => c.IsIgnored), Array.Empty<Message>().AsQueryable()).Any(), "all-ignored list is empty");
Check(new Conversation().IsIgnored == false, "new conversations are visible by default");
var ignoredJson = System.Text.Json.JsonSerializer.Serialize(new ConversationMessagesResponse(2, Array.Empty<MessageItem>(), 9) { IsIgnored = true },
    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
using (var json = System.Text.Json.JsonDocument.Parse(ignoredJson))
    Check(json.RootElement.GetProperty("isIgnored").GetBoolean(), "detail response exposes ignored state");
using (var sqlDb = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options))
{
    var listSql = ConversationReader.Query(sqlDb.Conversations, sqlDb.Messages).ToQueryString();
    Check(listSql.Contains("WHERE") && listSql.Contains("NOT") && listSql.Contains("IsIgnored"), "list exclusion translates to PostgreSQL");
    Check(ConversationMessageReader.PositionQuery(sqlDb.Conversations, 1).ToQueryString().Contains("NOT"), "next exclusion translates to PostgreSQL");
    Check(Equals(sqlDb.Model.FindEntityType(typeof(Conversation))!.FindProperty(nameof(Conversation.IsIgnored))!.GetDefaultValue(), false), "database default is false");
    var invalid = await ConversationIgnore.Handle(0, sqlDb, CancellationToken.None);
    Check(invalid is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 404 }, "invalid ignore ID returns 404 without database access");
}

var connection = Environment.GetEnvironmentVariable("REDFOX_TEST_POSTGRES");
if (string.IsNullOrWhiteSpace(connection)) Console.WriteLine("SKIP PostgreSQL assignment checks: set REDFOX_TEST_POSTGRES to a designated test database.");
else
{
    var schema = "foxx_conversation_test_" + Guid.NewGuid().ToString("N");
    await using var admin = new NpgsqlConnection(connection);
    await admin.OpenAsync();
    await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
    var cs = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
    RedFoxDbContext Context() => new(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql(cs).Options);
    Message Row(int id, double minutes, int? conversation = null) => new()
    {
        Id = id, Timestamp = time.AddMinutes(minutes), ConversationId = conversation,
        Fingerprint = MessageFingerprint.Create("Test", id, "Synthetic " + id),
        Text = "Synthetic " + id, SenderName = "Test"
    };
    try
    {
        await using (var setup = Context()) await setup.Database.MigrateAsync();
        await using (var setup = Context())
        {
            setup.Messages.AddRange(Row(1, 0), Row(2, 30), Row(3, 90));
            await setup.SaveChangesAsync();
        }
        await using (var db = Context())
            Check(await new ConversationAssigner(db).AssignAsync() == new AssignmentResult(3, 2, 0), "database initial assignment");
        await using (var db = Context())
            Check(await new ConversationAssigner(db).AssignAsync() == new AssignmentResult(0, 0, 0), "database repeat no-op");
        // Count actual database round trips at two different list sizes.
        var counter = new ReaderCounter();
        await using (var db = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>()
            .UseNpgsql(cs).AddInterceptors(counter).Options))
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var ids = await db.Conversations.OrderBy(c => c.StartedAt).Select(c => c.Id).ToArrayAsync();
            var tag = new Tag { Name = "Synthetic", NormalizedName = "SYNTHETIC" };
            db.Tags.Add(tag);
            await db.SaveChangesAsync();
            db.ConversationTags.Add(new() { ConversationId = ids[0], TagId = tag.Id });
            await db.SaveChangesAsync();
            counter.Reads = 0;
            var listed = (Microsoft.AspNetCore.Http.IValueHttpResult)await ConversationReader.Handle(db, CancellationToken.None);
            var rows = (IReadOnlyList<ConversationWithTags>)listed.Value!;
            Check(counter.Reads == 2 && rows[0].Tags.Single().Id == tag.Id && rows[1].Tags.Count == 0,
                "database list returns tags with exactly two queries");
            db.Conversations.AddRange(Enumerable.Range(1, 100).Select(i => new Conversation { StartedAt = time.AddDays(i), EndedAt = time.AddDays(i) }));
            await db.SaveChangesAsync();
            counter.Reads = 0;
            await ConversationReader.Handle(db, CancellationToken.None);
            Check(counter.Reads == 2, "102 conversations still use exactly two queries");
            await transaction.RollbackAsync();
        }
        int firstId, lastId;
        await using (var db = Context())
        {
            var actual = await ConversationReader.Query(db.Conversations, db.Messages).ToListAsync();
            Check(actual.Count == 2 && actual[0].MessageCount == 2 && actual[1].MessageCount == 1, "database conversation summaries and counts");
        }
        await using (var db = Context())
        {
            firstId = (await db.Messages.SingleAsync(m => m.Id == 1)).ConversationId!.Value;
            lastId = (await db.Messages.SingleAsync(m => m.Id == 3)).ConversationId!.Value;
            var existingResult = await ConversationMessageReader.Handle(firstId, db, CancellationToken.None);
            Check(existingResult is Microsoft.AspNetCore.Http.IValueHttpResult { Value: ConversationMessagesResponse actual }
                && actual.ConversationId == firstId && actual.NextConversationId == lastId
                && actual.Messages.Select(m => m.Id).SequenceEqual(new[] { 1, 2 }), "database conversation messages and next ID response");
            var lastResult = await ConversationMessageReader.Handle(lastId, db, CancellationToken.None);
            Check(lastResult is Microsoft.AspNetCore.Http.IValueHttpResult { Value: ConversationMessagesResponse last }
                && last.NextConversationId is null, "database last conversation returns null next ID");
            var missingResult = await ConversationMessageReader.Handle(int.MaxValue, db, CancellationToken.None);
            Check(missingResult is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 404 }, "database missing conversation returns 404");
            var emptyConversation = new Conversation { StartedAt = time, EndedAt = time };
            db.Conversations.Add(emptyConversation);
            await db.SaveChangesAsync();
            var emptyResult = await ConversationMessageReader.Handle(emptyConversation.Id, db, CancellationToken.None);
            Check(emptyResult is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 200 }
                && emptyResult is Microsoft.AspNetCore.Http.IValueHttpResult { Value: ConversationMessagesResponse emptyMessages }
                && emptyMessages.ConversationId == emptyConversation.Id && emptyMessages.Messages.Count == 0
                && emptyMessages.NextConversationId == lastId, "database empty conversation returns envelope and next ID");
            db.Conversations.Remove(emptyConversation);
            await db.SaveChangesAsync();
            db.Messages.AddRange(Row(4, -20), Row(5, 110), Row(6, 60));
            await db.SaveChangesAsync();
        }
        // The 60-minute new message bridges both old conversations, along with 110.
        await using (var db = Context())
            Check(await new ConversationAssigner(db).AssignAsync() == new AssignmentResult(0, 0, 3), "database bridge leaves full component unassigned");
        await using (var db = Context())
        {
            await db.Messages.Where(m => m.Id == 6).ExecuteDeleteAsync();
        }
        await using (var db = Context())
            Check(await new ConversationAssigner(db).AssignAsync() == new AssignmentResult(2, 0, 0), "database append/prepend reuse identities");
        await using (var db = Context())
        {
            Check((await db.Conversations.FindAsync(firstId))!.StartedAt == time.AddMinutes(-20)
                && (await db.Conversations.FindAsync(lastId))!.EndedAt == time.AddMinutes(110), "bounds expanded");
            Check((await db.Messages.FindAsync(1))!.ConversationId == firstId && (await db.Messages.FindAsync(3))!.ConversationId == lastId,
                "existing assignments preserved");
        }
        await using (var db = Context())
        {
            var beforeMessages = await db.Messages.CountAsync();
            var beforeConversations = await db.Conversations.CountAsync();
            var original = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == firstId);
            for (var i = 0; i < 2; i++)
            {
                var ignored = await ConversationIgnore.Handle(lastId, db, CancellationToken.None);
                Check(ignored is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 204 }, "database repeated ignore is idempotent");
            }
            Check((await ConversationReader.Query(db.Conversations, db.Messages).ToListAsync()).Select(c => c.Id).SequenceEqual(new[] { firstId }), "database ignored conversation absent from list");
            Check((await ConversationMessageReader.PositionQuery(db.Conversations, firstId).SingleAsync()).NextConversationId is null, "database next skips ignored conversation");
            var direct = await ConversationMessageReader.Handle(lastId, db, CancellationToken.None);
            Check(direct is Microsoft.AspNetCore.Http.IValueHttpResult { Value: ConversationMessagesResponse ignoredDetail }
                && ignoredDetail.IsIgnored && ignoredDetail.Messages.Count > 0, "database ignored conversation still exposes messages on direct request");
            var missingIgnore = await ConversationIgnore.Handle(int.MaxValue, db, CancellationToken.None);
            Check(missingIgnore is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 404 }, "database missing ignore target returns 404");
            await ConversationIgnore.Handle(firstId, db, CancellationToken.None);
            Check(!await ConversationReader.Query(db.Conversations, db.Messages).AnyAsync(), "database all ignored returns empty list");
            Check(await db.Messages.CountAsync() == beforeMessages && await db.Conversations.CountAsync() == beforeConversations,
                "ignore preserves messages and conversation records");
            var unchanged = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == firstId);
            Check(unchanged.StartedAt == original.StartedAt && unchanged.EndedAt == original.EndedAt, "ignore preserves boundaries");
            db.Messages.Add(Row(8, -30));
            await db.SaveChangesAsync();
        }
        await using (var db = Context())
        {
            Check(await new ConversationAssigner(db).AssignAsync() == new AssignmentResult(1, 0, 0), "grouping still appends messages to ignored conversations");
            Check((await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == firstId)).IsIgnored, "appending does not un-ignore conversation");
        }
        await using (var locked = new NpgsqlConnection(cs))
        {
            await locked.OpenAsync();
            await using var transaction = await locked.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", locked, transaction))
            {
                cmd.Parameters.AddWithValue("key", ConversationAssigner.LockKey);
                await cmd.ExecuteNonQueryAsync();
            }
            await using var db = Context();
            try { await new ConversationAssigner(db).AssignAsync(); throw new Exception("Expected busy assignment"); }
            catch (AssignmentInProgressException) { Check(true, "second assignment fails busy without changes"); }
            await transaction.RollbackAsync();
        }
        await using (var setup = Context())
        {
            setup.Messages.Add(Row(7, 500));
            await setup.SaveChangesAsync();
            await setup.Database.ExecuteSqlRawAsync("ALTER TABLE \"Messages\" ADD CONSTRAINT test_assignment_failure CHECK (\"Id\" <> 7 OR \"ConversationId\" IS NULL)");
        }
        await using (var db = Context())
        {
            var before = await db.Conversations.CountAsync();
            try { await new ConversationAssigner(db).AssignAsync(); throw new Exception("Expected assignment failure"); }
            catch (PostgresException ex) when (ex.SqlState == "23514") { }
            Check(await db.Conversations.CountAsync() == before && (await db.Messages.FindAsync(7))!.ConversationId is null,
                "failure rolls back new conversation and assignments");
        }
    }
    finally
    {
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
Console.WriteLine($"{checks} conversation checks passed.");

sealed class ReaderCounter : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
{
    public int Reads { get; set; }
    public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
        System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Reads++;
        return ValueTask.FromResult(result);
    }
}
