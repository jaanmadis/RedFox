using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;
using RedFox.Services;

var reader = new MessageReader(new EphemeralDataProtectionProvider());
var checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
    Console.WriteLine($"PASS {name}");
}
void Bad(Action action, string name)
{
    try { action(); } catch (ArgumentException) { Check(true, name); return; }
    throw new Exception($"Expected validation failure: {name}");
}
var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
var rows = new[]
{
    new Message { Id = 1, Timestamp = start.AddTicks(-10) },
    new Message { Id = 2, Timestamp = start },
    new Message { Id = 3, Timestamp = start.AddHours(1) },
    new Message { Id = 4, Timestamp = start.AddHours(1) },
    new Message { Id = 5, Timestamp = start.AddDays(1) }
};
var range = MessageReader.Parse("2026-12-01T00:00:00Z", "2026-12-02T00:00:00Z", "2");
var equivalent = MessageReader.Parse("2026-11-30T16:00:00-08:00", "2026-12-01T16:00:00-08:00", "2");
Check(range == equivalent, "offset boundaries normalize to UTC");
Check(MessageReader.Parse(null, null, null) == new MessageRange(null, null, 50), "unbounded dates and default page size");
Check(MessageReader.Parse(null, null, "200").PageSize == 200, "maximum page size accepted");
foreach (var value in new[] { "0", "201", "-1", "abc", "99999999999", "" })
    Bad(() => MessageReader.Parse(null, null, value), $"reject size {value}");
foreach (var value in new[] { "2026-12-01", "2026-12-01T00:00:00", "2026-13-01T00:00:00Z", "" })
    Bad(() => MessageReader.Parse(value, null, null), $"reject ambiguous/invalid date {value}");
Bad(() => MessageReader.Parse("2026-12-02T00:00:00Z", "2026-12-01T00:00:00Z", null), "reversed range");
Bad(() => MessageReader.Parse("2026-12-01T00:00:00Z", "2026-12-01T00:00:00Z", null), "empty range rejected");
var first = reader.Page(reader.Query(rows.AsQueryable(), range, null).ToList(), range);
Check(first.Items.Select(x => x.Id).SequenceEqual(new[] { 4, 3 }) && first.NextCursor is not null, "stable timestamp/id order with continuation");
var second = reader.Page(reader.Query(rows.AsQueryable(), equivalent, first.NextCursor).ToList(), equivalent);
Check(second.Items.Select(x => x.Id).SequenceEqual(new[] { 2 }) && second.NextCursor is null, "inclusive from/exclusive to; no duplicate or skipped tie");
Check(first.Items.All(x => x.Timestamp.Kind == DateTimeKind.Utc), "UTC response timestamps");
var empty = reader.Page(reader.Query(Array.Empty<Message>().AsQueryable(), range, null).ToList(), range);
Check(empty.Items.Count == 0 && empty.NextCursor is null, "empty page");
foreach (var cursor in new[] { "", "tampered", new string('a', 2049), first.NextCursor![..^4] + "aaaa" })
    Bad(() => reader.Query(rows.AsQueryable(), range, cursor), "reject invalid cursor");
Bad(() => reader.Query(rows.AsQueryable(), range with { From = null }, first.NextCursor), "cursor cannot change date filters");
var all = new List<int>();
string? next = null;
var unbounded = MessageReader.Parse(null, null, "1");
do
{
    var page = reader.Page(reader.Query(rows.AsQueryable(), unbounded, next).ToList(), unbounded);
    all.AddRange(page.Items.Select(x => x.Id));
    next = page.NextCursor;
} while (next is not null);
Check(all.SequenceEqual(new[] { 5, 4, 3, 2, 1 }), "all-time range paginated without omissions");

using var db = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>()
    .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
var sql = reader.Query(db.Messages.AsNoTracking(), range, first.NextCursor).ToQueryString();
Check(sql.Contains("LIMIT") && sql.Contains("ORDER BY") && sql.Contains("WHERE"), "PostgreSQL translates range/keyset/limit server-side");
Check(db.Model.FindEntityType(typeof(Message))!.GetIndexes().Any(i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "Timestamp", "Id" })), "composite index modeled");
foreach (var query in new[] { "?pageSize=201", "?from=2026-12-01", "?cursor=broken", "?pageSize=1&pageSize=2" })
{
    var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
    http.Request.QueryString = new Microsoft.AspNetCore.Http.QueryString(query);
    var result = await MessageReader.Handle(http.Request, db, reader, CancellationToken.None);
    Check(result is Microsoft.AspNetCore.Http.IStatusCodeHttpResult { StatusCode: 400 }, $"HTTP 400 for {query}");
}

// Opt-in execution against PostgreSQL. A transaction-local temporary table shadows
// Messages, so no existing conversation data is read or changed.
var connection = Environment.GetEnvironmentVariable("REDFOX_TEST_POSTGRES");
if (!string.IsNullOrEmpty(connection))
{
    await using var postgres = new RedFoxDbContext(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql(connection).Options);
    await postgres.Database.OpenConnectionAsync();
    await using var transaction = await postgres.Database.BeginTransactionAsync();
    await postgres.Database.ExecuteSqlRawAsync("""
        CREATE TEMPORARY TABLE "Messages" (
          "Id" integer PRIMARY KEY, "Timestamp" timestamptz NOT NULL,
          "SenderName" text NOT NULL, "Text" text NOT NULL,
          "Type" text NOT NULL, "IsUnsent" boolean NOT NULL, "ReactionsJson" text NOT NULL,
          "Fingerprint" varchar(64) NOT NULL, "ConversationId" integer NULL
        ) ON COMMIT DROP;
        CREATE INDEX ON "Messages" ("Timestamp", "Id");
        """);
    postgres.Messages.AddRange(rows);
    await postgres.SaveChangesAsync();
    var actualFirst = reader.Page(await reader.Query(postgres.Messages.AsNoTracking(), range, null).ToListAsync(), range);
    var actualSecond = reader.Page(await reader.Query(postgres.Messages.AsNoTracking(), range, actualFirst.NextCursor).ToListAsync(), range);
    Check(actualFirst.Items.Select(m => m.Id).SequenceEqual(new[] { 4, 3 })
        && actualSecond.Items.Select(m => m.Id).SequenceEqual(new[] { 2 }) && actualSecond.NextCursor is null,
        "PostgreSQL executes date boundaries and keyset pagination");
    await transaction.RollbackAsync();
}
else Console.WriteLine("SKIP PostgreSQL execution: set REDFOX_TEST_POSTGRES to a test connection string.");
Console.WriteLine($"{checks} message checks passed.");
