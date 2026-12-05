using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using RedFox.Data;
using RedFox.Models;

namespace RedFox.Services;

public record MessageItem(int Id, string SenderName, string Text, DateTime Timestamp, string Type, bool IsUnsent);
public record MessagePage(IReadOnlyList<MessageItem> Items, string? NextCursor);
public record MessageRange(DateTime? From, DateTime? To, int PageSize);

public sealed class MessageReader(IDataProtectionProvider protection)
{
    private readonly IDataProtector _cursorProtector = protection.CreateProtector("RedFox.Messages.Cursor.v1");
    private record Cursor(DateTime? From, DateTime? To, DateTime Timestamp, int Id);

    public static MessageRange Parse(string? from, string? to, string? pageSize)
    {
        static DateTime? Boundary(string? value, string name)
        {
            if (value is null) return null;
            // Require an ISO date-time with a timezone, never infer the server's timezone.
            if (!Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant)
                || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                throw new ArgumentException($"{name} must be an ISO 8601 date-time with Z or an explicit offset.");
            return parsed.UtcDateTime;
        }

        var start = Boundary(from, "from");
        var end = Boundary(to, "to");
        if (start.HasValue && end.HasValue && start >= end)
            throw new ArgumentException("from must be earlier than to.");
        var size = 50;
        if (pageSize is not null && (!int.TryParse(pageSize, NumberStyles.None, CultureInfo.InvariantCulture, out size)
            || size is < 1 or > 200))
            throw new ArgumentException("pageSize must be an integer from 1 to 200.");
        return new(start, end, size);
    }

    public IQueryable<Message> Query(IQueryable<Message> source, MessageRange range, string? cursor)
    {
        if (range.From is { } from) source = source.Where(m => m.Timestamp >= from);
        if (range.To is { } to) source = source.Where(m => m.Timestamp < to);
        if (cursor is not null)
        {
            Cursor position;
            try
            {
                if (cursor.Length is 0 or > 2048) throw new ArgumentException();
                position = JsonSerializer.Deserialize<Cursor>(_cursorProtector.Unprotect(cursor))
                    ?? throw new ArgumentException();
                if (position.From != range.From || position.To != range.To
                    || position.Timestamp.Kind != DateTimeKind.Utc || position.Id <= 0)
                    throw new ArgumentException();
            }
            catch (Exception ex) when (ex is ArgumentException or System.Security.Cryptography.CryptographicException or JsonException or FormatException)
            {
                throw new ArgumentException("Invalid cursor. Use the returned nextCursor with the same from/to filters.");
            }
            source = source.Where(m => m.Timestamp < position.Timestamp
                || (m.Timestamp == position.Timestamp && m.Id < position.Id));
        }
        return source.OrderByDescending(m => m.Timestamp).ThenByDescending(m => m.Id).Take(range.PageSize + 1);
    }

    public MessagePage Page(List<Message> rows, MessageRange range)
    {
        var more = rows.Count > range.PageSize;
        var items = rows.Take(range.PageSize).Select(m => new MessageItem(
            m.Id, m.SenderName, m.Text, DateTime.SpecifyKind(m.Timestamp, DateTimeKind.Utc), m.Type, m.IsUnsent)).ToList();
        var last = items.LastOrDefault();
        var next = more && last is not null
            ? _cursorProtector.Protect(JsonSerializer.Serialize(new Cursor(range.From, range.To, last.Timestamp, last.Id)))
            : null;
        return new(items, next);
    }

    public static async Task<IResult> Handle(HttpRequest request, RedFoxDbContext db, MessageReader reader, CancellationToken cancellationToken)
    {
        try
        {
            string? Single(string name)
            {
                if (!request.Query.TryGetValue(name, out var values)) return null;
                if (values.Count != 1) throw new ArgumentException($"{name} must appear only once.");
                return values[0];
            }
            var range = Parse(Single("from"), Single("to"), Single("pageSize"));
            var query = reader.Query(db.Messages.AsNoTracking(), range, Single("cursor"));
            return Results.Ok(reader.Page(await query.ToListAsync(cancellationToken), range));
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(statusCode: 400, title: "Invalid messages query", detail: ex.Message);
        }
    }
}
