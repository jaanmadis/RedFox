# Ignore conversations

Ignore is a boolean conversation state, separate from future content tags. Conversations.IsIgnored defaults to false in the model and database. No tag tables, deletion, or un-ignore API are introduced.

## API

```http
PUT /conversations/12/ignore
Authorization: Bearer <access-token>
```

No request body is needed. The endpoint uses the same BlueFoxOwner policy as /messages. Missing/invalid authentication yields 401; an authenticated caller failing owner/client/scope yields 403. An existing conversation returns 204, including when already ignored. A missing/nonpositive ID returns 404 after authorization. A single parameterized update inside a transaction makes repeated calls idempotent without a read-then-write race. Ignore shares the assignment/merge mutation lock and returns 409 if another conversation update is running.

## Browsing behavior

- GET /conversations excludes ignored conversations, retaining oldest-first StartedAt/Id ordering. It returns every nonignored conversation without pagination.
- nextConversationId skips ignored candidates, including multiple consecutive ignored conversations and timestamp ties. It is null when no later nonignored conversation remains.
- GET /conversations/{id}/messages still opens an ignored conversation directly. The response now includes isIgnored (true/false), alongside conversationId, messages, and nextConversationId. Its next pointer still selects a nonignored conversation.
- Ignore does not delete messages/conversations, alter timestamps, or remove assignments. General /messages and /hello2 reads are unchanged.
- Assigning later messages to an existing ignored conversation does not un-ignore it. New conversations default to visible.
- Filtering applies when the API is queried; already loaded browser lists/next pointers are not pushed updates automatically. A stale direct URL remains accessible intentionally.

## Rollout

Review/apply AddConversationIgnore before deploying/restarting the new API:

```powershell
dotnet ef database update --configuration Release
```

It adds a required boolean column defaulting to false. The shared local/Azure database is not changed until the migration is applied. The implementation did not apply it or mark any live conversation ignored. BlueFox was not edited; the additive response field does not require a parser change, but an Ignore button is separate future work. There is no public include-ignored filter or un-ignore operation yet. Ignored data remains available by known ID; this is not a security boundary or retention/deletion mechanism.

## Verification

Run dotnet run --project tests/ConversationChecks/ConversationChecks.csproj --configuration Release. Default checks cover list exclusion, skipping multiple/tied ignored successors, all-ignored/last cases, direct lookup, JSON flag, defaults, SQL translation, and invalid IDs. Optional REDFOX_TEST_POSTGRES checks in an explicitly designated test database also verify repeated PUT behavior, missing targets, real list/detail responses, preservation of messages/bounds, and grouping without un-ignore. Those tests create/drop a random test schema; do not target the shared production database. Real SQL execution and authenticated live requests remain pending when that opt-in configuration is absent.
