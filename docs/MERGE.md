# Merge conversations

## API

```http
POST /conversations/10/merge
Authorization: Bearer <access-token>
Content-Type: application/json

{"secondaryConversationId":30}
```

The route ID is the primary/surviving conversation. The body supplies the exact secondary to absorb; the server never substitutes a different target. The endpoint requires the same BlueFoxOwner policy as /messages. No BlueFox UI is added here.

Successful response (200):

```json
{
  "conversation": {
    "id": 10,
    "startedAt": "2026-12-01T00:00:00Z",
    "endedAt": "2026-12-01T01:20:00Z",
    "messageCount": 4
  },
  "absorbedConversationId": 30,
  "mergedMessageCount": 2,
  "nextConversationId": 90
}
```

mergedMessageCount counts messages moved from the secondary; messageCount counts all messages now in the primary. nextConversationId is recalculated after deletion and is null at the end. Timestamps remain UTC.

## Validation and behavior

- IDs must be positive and different: otherwise 400. Missing/malformed required JSON is rejected by normal request binding.
- Both conversations must exist: otherwise 404.
- Both must be nonignored, and secondary must be primary's next visible neighbor in StartedAt ASC, Id ASC order: otherwise 409. Ignored conversations between them are left untouched.
- A busy assignment/merge/ignore mutation also returns 409; retry later with the same IDs after refreshing if necessary.
- Missing/invalid token is 401; authenticated callers failing owner/client/scope are denied with 403.

One transaction reassigns every secondary message to primary, sets primary.StartedAt=min(primary, secondary) and primary.EndedAt=max(primary, secondary), and deletes secondary. Message IDs, fingerprints, content, and other fields do not change. Primary visibility is preserved; unrelated, ignored, and unassigned data remain untouched. Empty conversations can be merged. Any failure or cancellation before commit rolls back the entire operation.

## Concurrency and retry

Assignment, merge, and ignore share the same PostgreSQL transaction advisory lock across API instances. Assignment and merge additionally lock Messages and Conversations in the same order to stabilize message membership and chronological neighbors against imports or external writers. Reads remain available; import writes may wait. Locks release on transaction completion. Ignore now runs in a transaction and can return 409 while another mutation is active; its repeated successful behavior remains 204.

Repeating a successful merge with the exact original IDs returns 404 because the secondary is gone. It never automatically absorbs the new next conversation. If a response is lost, refresh the primary/list before deciding what to do; a network failure does not establish whether commit happened. There is no merge history, idempotency receipt, redirect, or undo feature yet. Old links to the secondary return 404.

Merge now preserves the union of conversation tags in the same transaction, deduplicating shared assignments before secondary deletion. Apply AddConversationTags before running this API version. See TAGS.md. Future notes or analysis associations still need explicit merge rules; stale analysis must not silently describe changed message membership.

## Rollout and verification

The merge summary filters the Conversation entity by primary ID before projecting ConversationSummary. Filtering the positional record after projection cannot be translated by EF/Npgsql and previously caused a 500 before commit. Default MergeChecks now translates the exact summary query without connecting to a database. An exception at this stage disposes the uncommitted transaction and rolls back the merge.

No schema changes or migration are needed. Deploy/restart RedFox with this endpoint and shared-lock changes together. No merge or schema/data update was run against the shared database during implementation.

```powershell
dotnet run --project tests/MergeChecks/MergeChecks.csproj --configuration Release
```

Default checks validate invalid IDs without database access, date-bound combination, shared lock identity, and response serialization. Optional REDFOX_TEST_POSTGRES checks require a designated isolated test database; they create/drop a random schema. They cover real message reassignment, ignored intermediates, rejection cases, two simultaneous merges, retry without absorbing a new neighbor, response counts, primary/content preservation, shared mutation lock contention, rollback after a late FK failure, and empty/equal-start merges. Docker was unavailable, so SQL execution checks remain pending. Do not target the shared production database with the test connection.
