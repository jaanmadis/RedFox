# Messages API

`GET /messages` uses the same validated-token and BlueFoxOwner policy as Hello2. Anonymous/invalid tokens receive 401; authenticated callers failing owner/client/scope restrictions receive 403. This does not add per-user data ownership or change /hello2 or /upload.

Example (bearer token required):

```http
GET /messages?from=2026-12-01T00:00:00Z&to=2026-12-02T00:00:00Z&pageSize=50
```

| Parameter | Contract |
| --- | --- |
| from | Optional inclusive lower bound |
| to | Optional exclusive upper bound |
| pageSize | Optional integer 1–200; default 50 |
| cursor | Optional opaque nextCursor from the preceding response |

Dates must have ISO date-time syntax `yyyy-MM-ddTHH:mm:ss[.fraction]Z` or an explicit `+/-HH:mm` offset. Seconds are required. Up to seven fractional digits are accepted. URL-encode parameters, particularly `+` offsets (use `%2B`), or use URLSearchParams. RedFox normalizes dates to UTC and never guesses the browser/server timezone. BlueFox should convert local date selections to explicit instants, using the next local midnight for an exclusive end-of-day boundary rather than assuming every day is 24 hours.

Omitting either bound leaves that end unbounded. Empty parameters, invalid dates, from >= to, duplicate parameters, invalid page sizes, and invalid cursors return 400 Problem Details. There is no unbounded page size even when both dates are omitted.

Response:

```json
{
  "items": [
    {
      "id": 123,
      "senderName": "Example",
      "text": "Hello",
      "timestamp": "2026-12-01T14:30:00Z",
      "type": "Generic",
      "isUnsent": false
    }
  ],
  "nextCursor": "opaque-value"
}
```

Results are ordered by Timestamp descending, then Id descending. Timestamps are UTC. Only the response DTO is exposed; ReactionsJson is not returned in this first reader endpoint. Empty results return items=[] and nextCursor=null. No total count is computed.

For subsequent pages, send nextCursor as cursor with the same from/to filters (or keep both omitted). The page size can change. Equivalent offset representations of the same bounds are accepted. The server fetches at most pageSize+1 rows to detect another page, and queries without EF tracking. Pagination is keyset-based, not offset-based. It is not a snapshot: imports/deletions between requests may change the available results; refresh from page one to see newly imported messages.

Cursors are protected with ASP.NET Data Protection and cannot be edited or reused with a different date range. They rely on the deployment's Data Protection key ring. Keep keys available across restarts/instances for continued pagination; a changed/lost key ring produces a 400 and the client must restart from page one. Do not log cursors or treat them as authentication tokens.

## Database rollout

Migration AddMessageTimestampIndex adds the (Timestamp, Id) index. It changes no message contents. PostgreSQL can scan this index backwards for the descending order. Review the generated migration before applying it; index creation on a large table can block writes, so schedule accordingly.

```powershell
dotnet ef database update --configuration Release
```

Use the intended database configuration and follow the existing backup/release procedure. The migration has been generated, not applied automatically. Current CI does not apply migrations. BlueFox integration and real authenticated browser/Azure acceptance remain separate work.
