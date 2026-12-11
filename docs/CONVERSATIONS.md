# Conversation assignment

## Conversation list

GET /conversations returns all nonignored summaries as a JSON array, ordered by StartedAt ascending then Id ascending. Each item contains id, startedAt, endedAt (UTC), and messageCount. No pagination, cursor, or page-size parameter is used. Empty results return []. Counts are computed in PostgreSQL in the same query; zero-message conversations are included and unassigned messages are excluded. No stored count or new migration is needed. This read endpoint requires the same BlueFoxOwner policy as assignment.

BlueFox's Load conversations button displays the full list with browser-local start/end times and message counts. An already requested list refreshes after successful assignment. The table does not yet open individual conversations.

`POST /conversations/assign` explicitly groups unassigned messages. No request body or parameters are required. It requires the same validated bearer token and BlueFoxOwner policy as /messages and /upload. There is no automatic grouping during upload; BlueFox has an explicit Assign conversations button.

Response (HTTP 200):

```json
{
  "messagesAssigned": 142,
  "conversationsCreated": 8,
  "messagesLeftUnassigned": 0
}
```

HTTP 401 means missing/invalid authentication; 403 means the owner/client/scope policy failed. HTTP 409 means another assignment run holds the database advisory lock; retry later. A completed repeat run with no new messages returns zero assignments/creations (ambiguous messages can remain).

## Conversation messages

GET /conversations/{conversationId:int}/messages returns an object containing conversationId, messages, and nextConversationId. The messages array contains every assigned message ordered by Timestamp ascending then Id ascending. It reuses MessageItem from /messages: id, senderName, text, timestamp (UTC), type, and isUnsent. No pagination, cursor, or page-size parameter is used. Other conversations and unassigned messages are excluded; fingerprint and reaction-storage fields are not exposed.

```json
{
  "conversationId": 12,
  "messages": [],
  "nextConversationId": 37
}
```

Next is the first conversation after the requested one in StartedAt ASC, Id ASC order, calculated in PostgreSQL alongside the selected conversation lookup. IDs need not be consecutive or chronological. nextConversationId is null for the last/only conversation, including when the last conversation is empty. Every call computes its own successor, so requesting 37 returns the next ID after 37. Adjacency is current at each lookup, not a frozen traversal snapshot. A next conversation can be deleted/reordered before a subsequent request; handle 404 by refreshing rather than guessing an ID.

This is a breaking response change from the previous plain array. Consumers must read response.messages rather than treating the whole response as an array. BlueFox adaptation is separate work; this backend change does not implement a Load next button or merge behavior.

The endpoint requires the same BlueFoxOwner policy as /messages. An approved request for a missing/nonpositive conversation ID returns 404; an existing empty conversation returns 200 with messages:[] and its next ID. Authentication/authorization runs first (401/403), so anonymous requests do not establish whether the conversation exists. Database filtering, projection, and ordering occur server-side without EF tracking. The existing ConversationId index supports the message filter. No migration or BlueFox change is part of this endpoint.

Example: GET /conversations/12/messages with a valid approved bearer token. The general GET /messages date-range/cursor API is unchanged. This new endpoint is read-only.

## Assignment rule

Messages are ordered by UTC timestamp, then ID. Consecutive gaps strictly below one hour belong to one connected episode. A gap of exactly one hour or longer starts a separate episode. The total episode length is unrestricted. One message or one sender alone is a valid episode.

For each connected run containing unassigned messages:

- No existing conversation assignment: create one conversation and assign its unassigned messages.
- One existing conversation identity: assign the unassigned messages to it. This handles appending, prepending, and filling gaps. Expand StartedAt/EndedAt as needed; never shrink existing boundaries.
- Multiple existing conversation identities: leave all unassigned messages in that connected run untouched. Do not merge or move existing assignments automatically.

Checking the whole connected run matters: several unassigned messages may jointly bridge existing conversations even when no single message touches both. Ambiguity therefore conservatively leaves the entire run's new messages unassigned, including extensions connected to that bridge. Other disconnected runs can still be assigned. Existing assigned messages and conversation IDs are never rewritten by grouping.

Example: conversation A at 10:00, new messages at 10:30/11:00, conversation B at 11:30. Both new messages remain unassigned because the chain bridges A and B. With only A at 10:00 and new messages at 10:30/11:00, both extend A.

This is a temporal grouping heuristic, not topic or reply analysis. Delayed replies separated by an hour will need future manual merging. Manual merge is now available via POST /conversations/{primaryId}/merge; see MERGE.md. Split/move/labels remain future work.

## Database and concurrency

AddMessageConversation adds nullable Messages.ConversationId, its index, and a restrictive foreign key to Conversations. Existing/newly imported messages stay unassigned until this action runs. Deleting a referenced conversation is blocked, rather than cascading message deletion.

Assignment runs in one transaction. A PostgreSQL transaction advisory lock prevents overlapping assignment runs across API instances. Table locks on Messages and Conversations keep imports/other writers from changing the sequence while planning and saving; reads remain available. Upload writes may wait until assignment completes. All locks release on commit/rollback or cancellation. No source message text is loaded or logged: the planner reads ID, timestamp, and existing conversation ID. The first version scans all message metadata in memory; it avoids per-message neighbor queries and uses batched assignment updates.

## Rollout and verification

Review/apply the migration to the intended database before starting the new API:

```powershell
dotnet ef database update --configuration Release
```

Local and Azure currently share that database. Migration application creates the relationship but does not run assignment. POST /conversations/assign is a separate data-changing action. Do not use it against real history until ready to persist the grouping. The implementation work did not apply the migration or run assignment against the shared database.

```powershell
dotnet run --project tests/ConversationChecks/ConversationChecks.csproj --configuration Release
```

Default tests exercise the pure planner. Optional REDFOX_TEST_POSTGRES integration checks use only an explicitly designated test database, create/drop a random schema, and verify migration, idempotency, bounds, bridge handling, advisory lock contention, and rollback. Do not point this variable at the shared production database. SQL execution and real authenticated endpoint acceptance remain pending when no test database is provided.

## Ignore filtering

See IGNORE.md. PUT /conversations/{id}/ignore marks the conversation ignored without deleting data. The list and nextConversationId exclude ignored rows. Direct detail access still succeeds and includes isIgnored. A known ignored conversation can still find its next nonignored neighbor. No un-ignore or include-ignored option is added.


## Manual merge

See MERGE.md for the explicit-primary/secondary API, visible-neighbor validation, response, rollback, and retry semantics. Assignment, merge, and ignore share the mutation lock; 409 can indicate any active conversation update. Ignored intermediates are not absorbed.
