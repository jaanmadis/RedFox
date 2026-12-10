# Text-message imports

POST /upload retains the BlueFoxOwner policy. The multipart JSON file must contain a messages array. Property names are case-insensitive; snake_case is unsupported.

```json
{"messages":[{"senderName":"Alice","timestamp":1700000000000,"text":"Hello","type":"Generic","isUnsent":false,"reactions":[]}]}
```

## Validation and response

- A messages array is required; empty is allowed. Null entries and malformed JSON/types return 400.
- Missing/null/blank text is skipped as non-text before sender/timestamp validation. Captions in text are preserved; attachments are ignored.
- Text entries require a nonblank sender and explicit integer Unix milliseconds in the supported date range. Zero is valid. Null characters in sender/text/type are rejected.
- Optional null type/reactions become empty string/array. No input contents are echoed in validation errors.
- Validate the whole file before writing. Insert batches of 500 inside one transaction; failure/cancellation rolls back all batches.
- Return imported, duplicatesSkipped, nonTextSkipped, and time. Counts sum to the input entry count. Duplicates include repeats within a file and previously imported messages. BlueFox's existing JSON display needs no change.

## Fingerprint v1

Hash exact sender + original Unix milliseconds + exact text with SHA-256. Canonical bytes are: big-endian int32 UTF-8 sender length, sender bytes, big-endian signed int64 timestamp, big-endian int32 UTF-8 text length, text bytes. Store lowercase hex (64 characters).

Do not trim, lowercase, or normalize Unicode. Metadata/reactions do not affect identity. Duplicate imports keep the existing row and metadata, not update it. Edited text creates a new fingerprint. Genuine messages with identical sender/time/text cannot be distinguished without a source ID. Fingerprints are not encryption or credentials.

A database unique index and parameterized PostgreSQL ON CONFLICT DO NOTHING enforce concurrent deduplication. Batched typed arrays avoid one database query per message. Consistent fingerprint ordering reduces overlapping-import deadlocks. Identity IDs can have gaps after conflicts/rollback; they are not counts.

## Rollout

AddMessageFingerprint backfills existing rows using the same frozen binary encoding and PostgreSQL's built-in SHA-256. No extension is required. Existing media-only rows are preserved. Duplicate fingerprints or non-finite/sub-millisecond legacy timestamps stop the migration for review; no rows are automatically deleted. Use normal transactional EF migration execution so failure rolls back schema/backfill changes.

Pause uploads, review the migration and backup/recovery options, apply it to the intended shared database, then deploy/restart the new importer. Old importer versions cannot supply the newly required Fingerprint column. Local/Azure currently share a database. Do not use nontransactional migration execution.

```powershell
dotnet ef database update --configuration Release
```

The migration was generated, not applied during implementation. Live data was not inspected or changed.

## Verification

```powershell
dotnet run --project tests/ImportChecks/ImportChecks.csproj --configuration Release
```

Default checks run without database access. Set REDFOX_TEST_POSTGRES only to a designated test database to run integration checks. They create/drop a random schema and cover SQL/.NET Unicode and negative-time hash parity, backfill, repeats/overlaps, concurrent imports, multi-batch rollback, and safe failure on legacy duplicates. Do not target the shared production database. Docker was unavailable; these opt-in SQL execution checks remain pending.

PostgreSQL documentation: [binary SHA-256 functions](https://www.postgresql.org/docs/16/functions-binarystring.html), [INSERT/ON CONFLICT](https://www.postgresql.org/docs/16/sql-insert.html).
