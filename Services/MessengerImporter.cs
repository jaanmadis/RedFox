using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using RedFox.Data;
using RedFox.Dtos;
using RedFox.Models;

namespace RedFox.Services;

public record ImportResult(int Imported, int DuplicatesSkipped, int NonTextSkipped);
public record PreparedImport(IReadOnlyList<Message> Messages, int TextCount, int NonTextSkipped);

public class MessengerImporter(RedFoxDbContext db)
{
    public static async Task<PreparedImport> PrepareAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        MessengerExport? export;
        try
        {
            export = await JsonSerializer.DeserializeAsync<MessengerExport>(stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, cancellationToken);
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid JSON or field types. Expected an object with a messages array and numeric Unix-millisecond timestamps.");
        }
        if (export?.Messages is null)
            throw new InvalidDataException("A messages array is required.");

        var unique = new Dictionary<string, Message>(StringComparer.Ordinal);
        var textCount = 0;
        var skipped = 0;
        foreach (var dto in export.Messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (dto is null) throw new InvalidDataException("The messages array cannot contain null entries.");
            if (string.IsNullOrWhiteSpace(dto.Text)) { skipped++; continue; }
            if (string.IsNullOrWhiteSpace(dto.SenderName) || dto.Timestamp is null)
                throw new InvalidDataException("Every text message requires senderName and an explicit Unix-millisecond timestamp.");
            if (dto.SenderName.Contains('\0') || dto.Text.Contains('\0') || dto.Type?.Contains('\0') == true)
                throw new InvalidDataException("Message strings cannot contain null characters.");
            DateTime timestamp;
            try { timestamp = DateTimeOffset.FromUnixTimeMilliseconds(dto.Timestamp.Value).UtcDateTime; }
            catch (ArgumentOutOfRangeException) { throw new InvalidDataException("A message timestamp is outside the supported date range."); }
            var fingerprint = MessageFingerprint.Create(dto.SenderName, dto.Timestamp.Value, dto.Text);
            textCount++;
            unique.TryAdd(fingerprint, new Message
            {
                Fingerprint = fingerprint,
                SenderName = dto.SenderName,
                Text = dto.Text,
                Timestamp = timestamp,
                Type = dto.Type ?? string.Empty,
                IsUnsent = dto.IsUnsent,
                ReactionsJson = JsonSerializer.Serialize(dto.Reactions ?? [])
            });
        }
        // Consistent conflict-lock order prevents overlapping uploads taking locks in reverse order.
        return new(unique.Values.OrderBy(m => m.Fingerprint, StringComparer.Ordinal).ToArray(), textCount, skipped);
    }

    public async Task<ImportResult> ImportAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        // Validate the entire file before touching the database.
        var prepared = await PrepareAsync(stream, cancellationToken);
        if (prepared.Messages.Count == 0) return new(0, 0, prepared.NonTextSkipped);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = 0;
        foreach (var batch in prepared.Messages.Chunk(500))
        {
            static NpgsqlParameter ArrayParameter<T>(string name, NpgsqlDbType type, T[] values) =>
                new(name, NpgsqlDbType.Array | type) { Value = values };
            object[] parameters =
            [
                ArrayParameter("fingerprints", NpgsqlDbType.Text, batch.Select(m => m.Fingerprint).ToArray()),
                ArrayParameter("senders", NpgsqlDbType.Text, batch.Select(m => m.SenderName).ToArray()),
                ArrayParameter("texts", NpgsqlDbType.Text, batch.Select(m => m.Text).ToArray()),
                ArrayParameter("timestamps", NpgsqlDbType.TimestampTz, batch.Select(m => m.Timestamp).ToArray()),
                ArrayParameter("types", NpgsqlDbType.Text, batch.Select(m => m.Type).ToArray()),
                ArrayParameter("unsent", NpgsqlDbType.Boolean, batch.Select(m => m.IsUnsent).ToArray()),
                ArrayParameter("reactions", NpgsqlDbType.Text, batch.Select(m => m.ReactionsJson).ToArray())
            ];
            inserted += await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "Messages" ("Fingerprint", "SenderName", "Text", "Timestamp", "Type", "IsUnsent", "ReactionsJson")
                SELECT * FROM unnest(@fingerprints, @senders, @texts, @timestamps, @types, @unsent, @reactions)
                ORDER BY 1
                ON CONFLICT ("Fingerprint") DO NOTHING
                """, parameters, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(inserted, prepared.TextCount - inserted, prepared.NonTextSkipped);
    }
}
