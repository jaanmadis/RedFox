using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RedFox.Data;
using RedFox.Models;
using RedFox.Services;

var checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
int? Status(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode;
var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
using (var unused = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql("Host=localhost;Database=unused;Username=unused").Options))
{
    foreach (var (primary, secondary) in new[] { (0, 1), (-1, 1), (1, 0), (1, -1), (1, 1) })
        Check(Status(await ConversationMerger.Handle(primary, new(secondary), unused, CancellationToken.None)) == 400, $"invalid targets {primary}/{secondary} rejected without database access");
    Check(TagManager.Normalize("  Work  ") == ("Work", "WORK"), "tag names trim and normalize case");
    Check(TagManager.Normalize("work")?.NormalizedName == TagManager.Normalize("WORK")?.NormalizedName, "case variants share a tag identity");
    Check(TagManager.Normalize(null) is null && TagManager.Normalize("   ") is null
        && TagManager.Normalize(new string('x', 101)) is null, "invalid tag names rejected");
    Check(Status(await TagManager.Create(new(" "), unused, CancellationToken.None)) == 400, "invalid create needs no database");
    Check(Status(await TagManager.Assign(0, 1, unused, CancellationToken.None)) == 404
        && Status(await TagManager.Remove(1, 0, unused, CancellationToken.None)) == 404, "invalid assignment IDs rejected");
    var tagModel = unused.Model.FindEntityType(typeof(Tag))!;
    Check(tagModel.GetIndexes().Any(i => i.IsUnique && i.Properties.Single().Name == "NormalizedName"), "normalized tag name has unique index");
    var assignmentModel = unused.Model.FindEntityType(typeof(ConversationTag))!;
    Check(assignmentModel.FindPrimaryKey()!.Properties.Select(p => p.Name).SequenceEqual(new[] { "ConversationId", "TagId" }), "assignments have composite unique key");
    Check(assignmentModel.GetForeignKeys().All(fk => fk.DeleteBehavior == DeleteBehavior.Cascade), "deleting tag or conversation cascades only assignments");
    Check(TagManager.Query(unused, 10).ToQueryString().Contains("EXISTS"), "conversation tag filtering translates in Npgsql");
    var primaryId = 10;
    var summarySql = ConversationMerger.SummaryQuery(unused, primaryId).Take(2).ToQueryString();
    Check(summarySql.Contains("WHERE") && summarySql.Contains("\"Id\" =")
        && summarySql.Contains("count(", StringComparison.OrdinalIgnoreCase),
        "merge summary filters entity ID before record projection and translates with Npgsql");
}
var a = new Conversation { Id = 10, StartedAt = time, EndedAt = time.AddHours(1) };
var b = new Conversation { Id = 30, StartedAt = time.AddHours(2), EndedAt = time.AddHours(3) };
Check(ConversationMerger.CombinedBounds(a, b) == new ConversationBounds(time, time.AddHours(3)), "min/max boundaries across separated conversations");
Check(ConversationMerger.CombinedBounds(b, a) == new ConversationBounds(time, time.AddHours(3)), "boundary calculation independent of argument order");
Check(ConversationMerger.CombinedBounds(a, new() { StartedAt = time, EndedAt = time.AddMinutes(10) }) == new ConversationBounds(time, time.AddHours(1)), "nested ranges do not shrink primary");
Check(!a.IsIgnored && a.EndedAt == time.AddHours(1), "boundary calculation does not mutate primary");
Check(ConversationMerger.ConflictReason(a, b, 30) is null, "visible explicit next pair is eligible");
Check(ConversationMerger.ConflictReason(a, b, 90) is not null, "stale/nonadjacent next ID rejected");
Check(ConversationMerger.ConflictReason(new() { Id = 10, IsIgnored = true }, b, 30) is not null, "ignored primary rejected");
Check(ConversationMerger.ConflictReason(a, new() { Id = 30, IsIgnored = true }, 30) is not null, "ignored secondary rejected");
Check(ConversationAssigner.LockKey == ConversationMutationLock.Key, "merge and assignment share the existing lock identity");
using (var json = JsonDocument.Parse(JsonSerializer.Serialize(new ConversationMergeResponse(new(10, time, time.AddHours(3), 7), 30, 4, 90),
    new JsonSerializerOptions(JsonSerializerDefaults.Web))))
    Check(json.RootElement.GetProperty("conversation").GetProperty("id").GetInt32() == 10
        && json.RootElement.GetProperty("absorbedConversationId").GetInt32() == 30
        && json.RootElement.GetProperty("mergedMessageCount").GetInt32() == 4
        && json.RootElement.GetProperty("nextConversationId").GetInt32() == 90, "merge response contract");

var connection = Environment.GetEnvironmentVariable("REDFOX_TEST_POSTGRES");
if (string.IsNullOrWhiteSpace(connection)) Console.WriteLine("SKIP PostgreSQL merge integration: set REDFOX_TEST_POSTGRES to a designated test database.");
else
{
    var schema = "foxx_merge_test_" + Guid.NewGuid().ToString("N");
    await using var admin = new NpgsqlConnection(connection);
    await admin.OpenAsync();
    await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
    var cs = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
    RedFoxDbContext Context() => new(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql(cs).Options);
    Conversation C(int id, int start, int end, bool ignored = false) => new() { Id = id, StartedAt = time.AddMinutes(start), EndedAt = time.AddMinutes(end), IsIgnored = ignored };
    Message M(int id, int? conversationId, int minute) => new()
    {
        Id = id, ConversationId = conversationId, Timestamp = time.AddMinutes(minute),
        SenderName = "Synthetic", Text = "Message " + id, Type = "Generic", ReactionsJson = "[]",
        Fingerprint = MessageFingerprint.Create("Synthetic", id, "Message " + id)
    };
    async Task<IResult> Merge(int primary, int secondary)
    {
        await using var db = Context();
        return await ConversationMerger.Handle(primary, new(secondary), db, CancellationToken.None);
    }
    try
    {
        await using (var setup = Context())
        {
            await setup.Database.MigrateAsync();
            setup.Conversations.AddRange(C(1, -120, -100), C(10, 0, 30), C(20, 40, 45, true), C(30, 60, 80), C(90, 120, 130));
            await setup.SaveChangesAsync();
            setup.Messages.AddRange(M(1, 10, 0), M(2, 10, 30), M(3, 30, 60), M(4, 30, 80), M(5, 20, 40), M(6, 90, 120), M(7, null, 150));
            await setup.SaveChangesAsync();
        }
        await using (var db = Context())
        {
            Check(Status(await TagManager.Create(new(" Work "), db, CancellationToken.None)) == 201, "create trimmed tag");
            Check(Status(await TagManager.Create(new("work"), db, CancellationToken.None)) == 409, "duplicate case variant conflicts");
            Check(Status(await TagManager.Create(new("Personal"), db, CancellationToken.None)) == 201, "create another tag");
            var ids = await db.Tags.OrderBy(t => t.Id).Select(t => t.Id).ToArrayAsync();
            foreach (var (conversation, tag) in new[] { (10, ids[0]), (30, ids[0]), (30, ids[1]), (20, ids[1]) })
                Check(Status(await TagManager.Assign(conversation, tag, db, CancellationToken.None)) == 204, "assign tag");
            Check(Status(await TagManager.Assign(10, ids[0], db, CancellationToken.None)) == 204
                && await db.ConversationTags.CountAsync(ct => ct.ConversationId == 10) == 1, "assignment is idempotent");
            Check(Status(await TagManager.Assign(999, ids[0], db, CancellationToken.None)) == 404, "missing conversation cannot be tagged");
            Check(Status(await TagManager.ListForConversation(90, db, CancellationToken.None)) == 200, "untagged conversation returns list");
        }
        Check(Status(await Merge(10, 90)) == 409, "reject nonadjacent secondary");
        Check(Status(await Merge(30, 10)) == 409, "reject reverse ordering");
        Check(Status(await Merge(20, 30)) == 409 && Status(await Merge(10, 20)) == 409, "reject ignored primary or secondary");
        Check(Status(await Merge(999, 30)) == 404 && Status(await Merge(10, 999)) == 404, "reject missing targets");
        string[] before;
        await using (var db = Context())
        {
            Check(await db.Conversations.CountAsync() == 5 && await db.Messages.CountAsync() == 7, "rejections preserve records");
            before = await db.Messages.OrderBy(m => m.Id).Select(m => m.Fingerprint + ":" + m.Text).ToArrayAsync();
        }
        var racing = await Task.WhenAll(Merge(10, 30), Merge(10, 30));
        Check(racing.Count(r => Status(r) == 200) == 1 && racing.All(r => Status(r) is 200 or 404 or 409), "simultaneous same-target merges cannot both execute");
        var success = (ConversationMergeResponse)((IValueHttpResult)racing.Single(r => Status(r) == 200)).Value!;
        Check(success.Conversation.Id == 10 && success.AbsorbedConversationId == 30 && success.MergedMessageCount == 2
            && success.Conversation.MessageCount == 4 && success.NextConversationId == 90, "response returns survivor, absorbed ID, actual moved count, and next");
        Check(success.Conversation.StartedAt == time && success.Conversation.EndedAt == time.AddMinutes(80), "merged date boundaries");
        Check(Status(await Merge(10, 30)) == 404, "retry exact IDs is safe and does not absorb a different next conversation");
        await using (var db = Context())
        {
            Check(await db.ConversationTags.CountAsync(ct => ct.ConversationId == 10) == 2
                && !await db.ConversationTags.AnyAsync(ct => ct.ConversationId == 30)
                && await db.ConversationTags.CountAsync(ct => ct.ConversationId == 20) == 1,
                "merge preserves union, deduplicates, removes secondary links and preserves unrelated tags");
            Check(!await db.Conversations.AnyAsync(c => c.Id == 30) && await db.Conversations.CountAsync() == 4, "secondary deleted and primary retained");
            Check((await db.Messages.Where(m => m.ConversationId == 10).OrderBy(m => m.Id).Select(m => m.Id).ToArrayAsync()).SequenceEqual(new[] { 1, 2, 3, 4 }), "secondary messages reassigned");
            Check((await db.Messages.FindAsync(5))!.ConversationId == 20 && (await db.Conversations.FindAsync(20))!.IsIgnored, "intervening ignored conversation untouched");
            Check((await db.Messages.FindAsync(6))!.ConversationId == 90 && (await db.Messages.FindAsync(7))!.ConversationId is null, "unrelated and unassigned messages untouched");
            Check((await db.Messages.OrderBy(m => m.Id).Select(m => m.Fingerprint + ":" + m.Text).ToArrayAsync()).SequenceEqual(before), "message identity/content preserved");
            Check(!(await db.Conversations.FindAsync(10))!.IsIgnored, "primary visibility preserved");
        }
        await using (var locked = new NpgsqlConnection(cs))
        {
            await locked.OpenAsync();
            await using var tx = await locked.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", locked, tx))
            {
                cmd.Parameters.AddWithValue("key", ConversationMutationLock.Key);
                await cmd.ExecuteNonQueryAsync();
            }
            Check(Status(await Merge(10, 90)) == 409, "merge detects shared mutation lock contention");
            await using var db = Context();
            Check(Status(await TagManager.Create(new("Busy"), db, CancellationToken.None)) == 409, "tag writes coordinate with merge lock");
            Check(Status(await ConversationIgnore.Handle(10, db, CancellationToken.None)) == 409, "ignore coordinates with merge lock");
            try { await new ConversationAssigner(db).AssignAsync(); throw new Exception("Expected assignment lock conflict"); }
            catch (AssignmentInProgressException) { Check(true, "assignment coordinates with merge lock"); }
            await tx.RollbackAsync();
        }
        await using (var db = Context())
        {
            db.Conversations.AddRange(C(100, 300, 310), C(110, 330, 340));
            await db.SaveChangesAsync();
            db.Messages.AddRange(M(8, 100, 300), M(9, 110, 330));
            await db.SaveChangesAsync();
            var rollbackTag = await db.Tags.Select(t => t.Id).FirstAsync();
            db.ConversationTags.Add(new() { ConversationId = 110, TagId = rollbackTag });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE \"MergeBlocker\" (\"ConversationId\" integer REFERENCES \"Conversations\" (\"Id\")); INSERT INTO \"MergeBlocker\" VALUES (110)");
        }
        try { await Merge(100, 110); throw new Exception("Expected blocked secondary deletion"); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation) { }
        await using (var db = Context())
        {
            Check((await db.Conversations.FindAsync(100))!.EndedAt == time.AddMinutes(310)
                && await db.Conversations.AnyAsync(c => c.Id == 110)
                && (await db.Messages.FindAsync(9))!.ConversationId == 110, "late deletion failure rolls back messages and boundaries");
            Check(!await db.ConversationTags.AnyAsync(ct => ct.ConversationId == 100)
                && await db.ConversationTags.AnyAsync(ct => ct.ConversationId == 110), "failed merge rolls back copied tags and preserves secondary tags");
            db.Conversations.AddRange(C(200, 600, 610), C(210, 630, 640), C(300, 900, 901), C(310, 900, 902));
            await db.SaveChangesAsync();
        }
        await using (var db = Context())
        {
            var tagId = await db.Tags.OrderBy(t => t.Id).Select(t => t.Id).FirstAsync();
            Check(Status(await TagManager.Remove(10, tagId, db, CancellationToken.None)) == 204
                && Status(await TagManager.Remove(10, tagId, db, CancellationToken.None)) == 204, "remove assignment is idempotent");
            Check(Status(await TagManager.Delete(tagId, db, CancellationToken.None)) == 204, "delete tag");
            Check(!await db.ConversationTags.AnyAsync(ct => ct.TagId == tagId)
                && await db.Conversations.AnyAsync(c => c.Id == 10), "tag deletion removes links, preserves conversations");
        }
        var empty = (ConversationMergeResponse)((IValueHttpResult)await Merge(200, 210)).Value!;
        Check(empty.MergedMessageCount == 0 && empty.Conversation.MessageCount == 0 && empty.Conversation.EndedAt == time.AddMinutes(640), "empty conversations merge safely");
        var tied = (ConversationMergeResponse)((IValueHttpResult)await Merge(300, 310)).Value!;
        Check(tied.Conversation.EndedAt == time.AddMinutes(902) && tied.NextConversationId is null, "same-start ID tie ordering and end-of-chain merge");
    }
    finally
    {
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
Console.WriteLine($"{checks} merge checks passed.");
