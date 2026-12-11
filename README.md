# Foxx / RedFox API

.NET 10 minimal API using Microsoft.Identity.Web, EF Core 9, and PostgreSQL. Companion frontend: C:\Dev\BlueFox\bluefox. Current scope is single-user; data is shared, with no per-user ownership.

## Local setup

Prerequisites: .NET 10 SDK, Docker/Compose, configured Entra SPA/API registrations, a trusted ASP.NET HTTPS development certificate, and an EF CLI compatible with EF Core 9.

Review docker-compose.yml and configure its local password through ignored local configuration as appropriate. PostgreSQL uses port 5432, database/user redfox, and a persistent named volume. Never delete that volume to troubleshoot startup without explicit authorization.

Provide backend settings through ignored appsettings.Development.json or environment variables:

| Configuration key | Environment variable |
| --- | --- |
| AzureAd:Instance | AzureAd__Instance |
| AzureAd:TenantId | AzureAd__TenantId |
| AzureAd:ClientId | AzureAd__ClientId |
| ConnectionStrings:DefaultConnection | ConnectionStrings__DefaultConnection |

Match the connection string to the actual PostgreSQL instance and credentials. Do not commit passwords. The API client ID is distinct from the SPA client ID.

Run from this repository:

```powershell
docker compose up -d postgres
dotnet restore
dotnet build --configuration Release
dotnet ef database update
dotnet run --launch-profile https
```

If dotnet ef is unavailable, install a compatible EF Core 9 tool first. The API does not automatically apply migrations. Review pending migrations before applying them to an existing database.

HTTPS listens on https://localhost:7274; HTTP on http://localhost:5023 redirects to HTTPS. Frontend calls must use HTTPS directly. If needed, run `dotnet dev-certs https --trust` interactively under your normal Windows account. Run the API under the account owning its certificate.

Start BlueFox separately. CORS permits http://localhost:5173 and https://agreeable-tree-0c916ce1e.4.azurestaticapps.net through one named policy, before authentication. Actual API authorization remains required.

## Endpoints and limitations

GET /conversations/{id}/messages now returns { conversationId, messages, nextConversationId }, not a plain array. Next follows conversation StartedAt/Id order and is null at the end; every subsequent call returns its own next ID. Existing clients must read the messages property. See docs/CONVERSATIONS.md. Authorization and general /messages behavior are unchanged; no database migration is needed.

The Conversations model defines an integer identity Id and required UTC StartedAt/EndedAt timestamps. AddMessageConversation adds nullable message assignments. POST /conversations/assign groups unassigned messages with a one-hour gap rule, reuses existing conversations, and preserves ambiguous bridges for review. See docs/CONVERSATIONS.md. Remember that local RedFox and Azure currently use the same cloud database; database update and assignment affect that shared database.

| Endpoint | Access | Behavior |
| --- | --- | --- |
| GET /hello | Anonymous | Greeting and time |
| GET /hello2 | Configured owner through BlueFox, with access_as_user scope | Latest two messages across the shared table |
| GET /messages | Same BlueFoxOwner policy as /hello2 | Date-filtered, cursor-paginated messages |
| GET /conversations | Same BlueFoxOwner policy as /messages | All nonignored summaries, oldest first, with message counts |
| PUT /conversations/{conversationId:int}/ignore | Same BlueFoxOwner policy as /messages | Idempotently marks a conversation ignored; 204 or 404 |
| POST /conversations/{primaryId:int}/merge | Same BlueFoxOwner policy as /messages | Absorbs the explicit next visible conversation transactionally |
| GET /conversations/{conversationId:int}/messages | Same BlueFoxOwner policy as /messages | All assigned messages in chronological order; 404 if conversation is missing |
| POST /conversations/assign | Same BlueFoxOwner policy as /messages | Assigns unassigned messages; creates/extends conversations |
| POST /upload | Same BlueFoxOwner policy as /messages | Imports the first multipart file |

Imports deduplicate text messages using a unique SHA-256 fingerprint of exact sender, Unix-millisecond timestamp, and text. Blank/non-text entries are skipped; captions in text are retained. See docs/IMPORTS.md for validation, counts, and migration rollout. Per-user ownership remains unimplemented. Conversation metadata is not persisted. DTO property names define the supported input; case-insensitive matching does not translate snake_case. Validate a representative synthetic export before supporting another format.

### Private endpoint authorization

GET /hello2, GET /messages, POST /upload, and POST /conversations/assign all require the BlueFoxOwner policy.

The BlueFoxOwner policy supplements normal JWT validation for these private endpoints. It requires the configured AzureAd:TenantId, BlueFoxAccess:UserObjectId, BlueFoxAccess:ClientId, and the exact delegated access_as_user scope. It accepts azp for v2 tokens and appid for v1 tokens. Missing or invalid configuration denies access. IDs are public identifiers, not secrets. Environment overrides are BlueFoxAccess__UserObjectId and BlueFoxAccess__ClientId; verify these and AzureAd__TenantId in Azure before release.

No/invalid bearer token yields 401; an authenticated caller failing the policy yields 403. The API still has a public network address: a copied valid bearer token can be replayed outside BlueFox. Upload authorization is checked before the file is read or imported.

## Azure runbook

The GitHub workflow builds/publishes .NET 10 and deploys to App Service redfox-api on main pushes or manual dispatch. Do not push main as a harmless backup: it triggers deployment.

Before an authorized release:

1. Verify hosting runtime, deployed HTTPS endpoint, workflow credentials/OIDC, and required settings listed above. Keep production connection credentials in hosting configuration.
2. Verify PostgreSQL network access/TLS and a controlled migration procedure with backup/recovery. The current workflow does not apply migrations.
3. Configure CORS for the exact deployed frontend origin. Source permits local BlueFox and the exact current production origin; environment-based origins remain planned. Redeploy RedFox to apply changes.
4. Verify Entra tenant/audience, API delegated permission/consent, and exact SPA redirect URLs. Restrict access to the intended account while data remains shared, and test that restriction. The Azure account restriction is not yet verified.
5. Run docs/VERIFICATION.md against deployed URLs, inspect sanitized logs, and record deployed commits. Review rollback options; application rollback does not reverse database schema changes automatically.

Azure operation is not established by the presence of workflow files. See docs/ROADMAP.md for remaining work.

## Ignore state

Conversations have IsIgnored (default false). Ignored conversations are excluded from the list and next pointer; direct message responses remain available and include isIgnored. PUT /conversations/{id}/ignore uses the existing owner/client/scope policy. It preserves data and boundaries. Apply the AddConversationIgnore migration before rollout; no un-ignore API or BlueFox control is included. See docs/IGNORE.md.


## Merge conversations

Merge summary lookup filters by entity ID before DTO projection, with an offline Npgsql translation regression check in MergeChecks. Restart RedFox after rebuilding to load this fix; no migration is required.

POST /conversations/{primaryId}/merge accepts secondaryConversationId. Both targets must be nonignored, and secondary must be the next visible neighbor. It moves messages, expands min/max boundaries, deletes secondary, and returns the updated summary, moved count, and new next ID. Shared mutation locking coordinates assignment/ignore/merge; ignore can now return 409 when busy. No migration is needed; see docs/MERGE.md. No live merge was executed during implementation.

## Conversation tags

Tags and ConversationTags support zero or many labels per conversation, independent of IsIgnored. Protected APIs list/create/delete tags and list/add/remove conversation assignments. Names are trimmed and unique ignoring case; merges transactionally preserve the union of both conversations' tags. GET /conversations includes tags as [{id,name}] on every summary, with [] for untagged conversations. Merge and detail response shapes remain unchanged. Apply AddConversationTags before deploying/restarting the updated API, including merge. See docs/TAGS.md for routes, status codes, migration and verification. No BlueFox changes or live migration are included.

Conversation list tags use two bulk SELECTs for a nonempty list: one for ordered summaries/message counts, one joined query for all visible conversations' tags. A lookup combines them in memory, with no per-conversation query. An empty list uses only the summary query. Existing authorization and ignored filtering remain in place. No additional migration is required beyond AddConversationTags; restart/deploy RedFox to load the change. BlueFox is unchanged.
