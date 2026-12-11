# Conversation tags

Tags are shared in the current single-user model. IsIgnored remains independent. No tags are seeded and no BlueFox changes are included.

## Schema and rules

Tags contains Id, Name, and NormalizedName. Names are trimmed, required, and limited to 100 UTF-16 characters; invariant-uppercase NormalizedName has a unique index. Work and work conflict. Display casing from creation is preserved. Internal whitespace and accents are preserved. ConversationTags has composite primary key (ConversationId, TagId), with cascading foreign keys to Tags and Conversations. A conversation may have zero tags and each tag may label many conversations. Deleting a tag deletes its assignments, never its conversations. Renaming, filtering conversations by tag, and AI provenance are deferred.

## APIs

All routes require BlueFoxOwner, exactly like /messages: missing/invalid tokens return 401, policy failures 403.

| Method and route | Result |
| --- | --- |
| GET /tags | 200 array of {id,name}, sorted by normalized name then ID |
| GET /tags/{tagId} | 200 {id,name}, or 404 |
| POST /tags | Body {"name":"Work"}; 201 {id,name} and Location, 400 invalid name, 409 duplicate |
| DELETE /tags/{tagId} | 204 deleted (assignments cascade), 404 missing |
| GET /conversations/{conversationId}/tags | 200 array of {id,name}; [] for untagged, 404 missing conversation |
| PUT /conversations/{conversationId}/tags/{tagId} | No body; 204, including repeated assignment; 404 missing conversation/tag |
| DELETE /conversations/{conversationId}/tags/{tagId} | 204, including already absent assignment; 404 missing conversation/tag |

Ignored conversations may still be tagged/read directly. Mutations share the existing conversation advisory lock and return 409 when another coordinated mutation is running. Database constraints enforce unique names, unique assignments and valid references. API mutations serialize via the shared lock; direct SQL writers must respect those constraints and coordinate separately.

## Merge

Within the existing merge transaction, secondary tag IDs are inserted for primary using parameterized INSERT SELECT ON CONFLICT DO NOTHING, before secondary deletion. This preserves the union without duplicate assignments, including secondary-only tags. Old secondary assignments cascade away. Any failure before commit rolls back tags, messages, boundaries and deletion together. GET /conversations now includes tags: [{id,name}] per summary, with [] when none are assigned. Tags are ordered by normalized name then ID. Two bulk queries retrieve summaries and all visible assignments; an empty list skips the tag query. No query is issued per conversation. The merge and message-detail response contracts remain unchanged; the dedicated conversation-tags endpoint also remains available.

## Rollout and verification

Review and apply AddConversationTags before running this API version (including merge):

```powershell
dotnet ef database update --configuration Release
```

This command affects the configured database, currently shared by local/Azure. The migration was generated but not applied during implementation. Deploy/restart the updated API after migration; BlueFox requires no changes.

Run dotnet run --project tests/MergeChecks/MergeChecks.csproj --configuration Release. Default checks cover normalization/validation, keys/cascades, query translation and merge rules. Optional REDFOX_TEST_POSTGRES uses only a designated isolated test database and a random schema, testing create/conflict, idempotent assignment/removal, missing parents, tag union with shared and secondary-only tags, unrelated tags, cascade deletion, shared lock contention and rollback. No live data was read or modified. PostgreSQL execution and authenticated API acceptance remain pending when a test database is unavailable.
