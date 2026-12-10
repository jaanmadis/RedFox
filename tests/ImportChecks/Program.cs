using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using RedFox.Data;
using RedFox.Services;

var count = 0;
void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); count++; }
MemoryStream Json(string value) => new(Encoding.UTF8.GetBytes(value));
string Payload(params object[] messages) => JsonSerializer.Serialize(new { messages });
object Text(string sender = "Alice", long timestamp = 1700000000000, string text = "Hello") => new { senderName = sender, timestamp, text };
async Task Invalid(string payload, string name)
{
    try { await MessengerImporter.PrepareAsync(Json(payload)); }
    catch (InvalidDataException) { Check(true, name); return; }
    throw new Exception("Expected rejection: " + name);
}
var a = MessageFingerprint.Create("Alice", 1700000000000, "Hello");
Check(a.Length == 64 && a == MessageFingerprint.Create("Alice", 1700000000000, "Hello"), "deterministic SHA-256");
Check(a != MessageFingerprint.Create("Bob", 1700000000000, "Hello"), "sender distinguishes messages");
Check(a != MessageFingerprint.Create("Alice", 1700000000001, "Hello"), "timestamp distinguishes messages");
Check(a != MessageFingerprint.Create("Alice", 1700000000000, "Hello "), "exact whitespace retained");
Check(MessageFingerprint.Create("a|b", 1, "c") != MessageFingerprint.Create("a", 1, "b|c"), "unambiguous field encoding");
var prepared = await MessengerImporter.PrepareAsync(Json(Payload(Text(), Text(), Text(text: "Other"), Text(sender: "Bob"),
    new { text = " " }, new { photos = new[] { "ignored" } })));
Check(prepared.Messages.Count == 3 && prepared.TextCount == 4 && prepared.NonTextSkipped == 2, "dedup within file, same-time differences, media skip");
Check(prepared.Messages.All(m => m.Timestamp.Kind == DateTimeKind.Utc), "stored timestamps UTC");
Check((await MessengerImporter.PrepareAsync(Json(Payload(Text(timestamp: 0))))).Messages.Count == 1, "explicit Unix zero accepted");
Check((await MessengerImporter.PrepareAsync(Json(Payload(new { senderName = "Alice", timestamp = 1, text = "Caption", photos = new[] { "image" } })))).Messages.Count == 1, "caption text retained");
Check((await MessengerImporter.PrepareAsync(Json("{\"MESSAGES\":[]}"))).Messages.Count == 0, "case insensitive and empty array");
await Invalid("{", "malformed JSON");
await Invalid("{}", "missing messages");
await Invalid("null", "null export");
await Invalid("{\"messages\":null}", "null messages");
await Invalid("{\"messages\":[null]}", "null entry");
await Invalid(Payload(new { senderName = "Alice", text = "Hello" }), "missing timestamp");
await Invalid(Payload(new { timestamp = 1, text = "Hello" }), "missing sender");
await Invalid(Payload(Text(timestamp: long.MaxValue)), "out of range timestamp");
await Invalid(Payload(Text(text: "a\0b")), "PostgreSQL null character rejected");
await Invalid(Payload(new { senderName = "Alice", timestamp = "123", text = "Hello" }), "wrong field type");
var edited = await MessengerImporter.PrepareAsync(Json(Payload(new { senderName = "Alice", timestamp = 1700000000000L, text = "Hello", type = "Changed", isUnsent = true, reactions = new[] { "changed" } })));
Check(edited.Messages[0].Fingerprint == a, "reactions and metadata do not change identity");
using (var canceled = new CancellationTokenSource())
{
    canceled.Cancel();
    try { await MessengerImporter.PrepareAsync(Json(Payload(Text())), canceled.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { Check(true, "cancellation honored"); }
}

var connection = Environment.GetEnvironmentVariable("REDFOX_TEST_POSTGRES");
if (string.IsNullOrWhiteSpace(connection)) Console.WriteLine("SKIP PostgreSQL integration: set REDFOX_TEST_POSTGRES to an isolated test database.");
else
{
    // Only opt-in test connection is used. All objects live in a fresh random schema.
    var schema = "foxx_import_test_" + Guid.NewGuid().ToString("N");
    await using var admin = new NpgsqlConnection(connection);
    await admin.OpenAsync();
    await using (var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await create.ExecuteNonQueryAsync();
    var cs = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
    RedFoxDbContext Context() => new(new DbContextOptionsBuilder<RedFoxDbContext>().UseNpgsql(cs).Options);
    try
    {
        await using var db = Context();
        var migrations = db.Database.GetMigrations().ToArray();
        var migrator = db.GetService<IMigrator>();
        var fingerprintIndex = Array.FindIndex(migrations, m => m.EndsWith("_AddMessageFingerprint"));
        var beforeFingerprint = migrations[fingerprintIndex - 1];
        var fingerprintMigration = migrations[fingerprintIndex];
        await migrator.MigrateAsync(beforeFingerprint);
        const string sender = "Täst 😀";
        const string body = "\"text\"\nõ end ";
        const long legacyTime = -123456789;
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Messages\" (\"SenderName\", \"Text\", \"Timestamp\", \"Type\", \"IsUnsent\", \"ReactionsJson\") VALUES ({sender}, {body}, {DateTimeOffset.FromUnixTimeMilliseconds(legacyTime).UtcDateTime}, 'Generic', false, '[]')");
        await migrator.MigrateAsync(fingerprintMigration);
        await migrator.MigrateAsync(); // Bring later columns up before querying the current EF model.
        Check((await db.Messages.SingleAsync()).Fingerprint == MessageFingerprint.Create(sender, legacyTime, body), "migration/.NET Unicode and negative timestamp hash parity");
        Check((await new MessengerImporter(db).ImportAsync(Json(Payload(Text(sender, legacyTime, body))))).DuplicatesSkipped == 1, "backfilled message deduplicates");
        var importer = new MessengerImporter(db);
        var first = await importer.ImportAsync(Json(Payload(Text(), Text(), Text(text: "Other"), new { text = "" })));
        Check(first == new ImportResult(2, 1, 1), "first import counts");
        Check(await importer.ImportAsync(Json(Payload(Text(), Text(text: "Other")))) == new ImportResult(0, 2, 0), "repeat upload idempotent");
        Check(await importer.ImportAsync(Json(Payload(Text(), Text(text: "New")))) == new ImportResult(1, 1, 0), "overlapping upload");
        await using var db2 = Context();
        var concurrentPayload = Payload(Enumerable.Range(0, 20).Select(i => Text(text: "Concurrent " + i)).ToArray());
        var results = await Task.WhenAll(importer.ImportAsync(Json(concurrentPayload)), new MessengerImporter(db2).ImportAsync(Json(concurrentPayload)));
        Check(results.Sum(x => x.Imported) == 20 && results.Sum(x => x.DuplicatesSkipped) == 20, "concurrent imports do not duplicate");
        var rollbackPayload = Payload(Enumerable.Range(0, 501).Select(i => Text(text: "Rollback " + i)).ToArray());
        var rollbackPrepared = await MessengerImporter.PrepareAsync(Json(rollbackPayload));
        var blocked = rollbackPrepared.Messages[^1].Fingerprint;
        if (blocked.Length != 64 || blocked.Any(c => !char.IsAsciiHexDigit(c))) throw new Exception("Invalid test fingerprint");
#pragma warning disable EF1002 // DDL cannot bind a CHECK constant; blocked is validated generated hexadecimal.
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE \"Messages\" ADD CONSTRAINT test_failure CHECK (\"Fingerprint\" <> '{blocked}')");
#pragma warning restore EF1002
        var before = await db.Messages.CountAsync();
        try { await importer.ImportAsync(Json(rollbackPayload)); throw new Exception("Expected batch failure"); }
        catch (PostgresException ex) when (ex.SqlState == "23514") { }
        Check(await db.Messages.CountAsync() == before, "second batch failure rolls back first batch");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Messages\" DROP CONSTRAINT test_failure");
        await migrator.MigrateAsync(beforeFingerprint);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO \"Messages\" (\"SenderName\", \"Text\", \"Timestamp\", \"Type\", \"IsUnsent\", \"ReactionsJson\") SELECT \"SenderName\", \"Text\", \"Timestamp\", \"Type\", \"IsUnsent\", \"ReactionsJson\" FROM \"Messages\" LIMIT 1");
        try { await migrator.MigrateAsync(fingerprintMigration); throw new Exception("Expected duplicate migration failure"); }
        catch (PostgresException ex) when (ex.SqlState == "P0001") { Check(true, "duplicate backfill fails safely"); }
        var remaining = await db.Database.SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM \"Messages\"").SingleAsync();
        Check(remaining == before + 1, "failed migration preserves legacy rows");
    }
    finally
    {
        // Schema name is generated above, never supplied by input.
        await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
        await drop.ExecuteNonQueryAsync();
    }
}
Console.WriteLine($"{count} import checks passed.");
