# Verification process

## Conversation assignment

ConversationChecks also covers per-conversation message filtering, chronological/tie ordering, DTO fields, empty results, more than 200 messages without truncation, Npgsql SQL translation, and nonpositive-ID 404 handling without database access. Optional SQL checks exercise existing/missing/empty conversations through the handler. After deployment, verify GET /conversations/{id}/messages requires the same authorization as /messages, returns every assigned message oldest first, returns 404 for missing conversations, and returns an envelope with messages:[] for an existing empty conversation. Real PostgreSQL and authenticated browser acceptance remain pending unless the opt-in tests are run. No shared database changes are required.

ConversationChecks also tests list ordering with equal start times, accurate/zero message counts, exclusion of unassigned messages, preserved timestamps, empty results, and Npgsql translation without LIMIT. Optional PostgreSQL execution verifies actual summary counts. After deployment, verify GET /conversations returns 401 without a token and all summaries as an oldest-first array for an approved caller. Live SQL/browser acceptance for this read endpoint remains pending; no shared database writes were performed for it.

Run `dotnet run --project tests/ConversationChecks/ConversationChecks.csproj --configuration Release`. Pure checks cover one-hour boundaries, long chains, equal timestamps, append/prepend/fill, ambiguous bridges, preservation of IDs, and repeat runs. See CONVERSATIONS.md for opt-in PostgreSQL checks in a designated test database. No migration or assignment was run against shared history during implementation. After rollout, verify POST /conversations/assign gives 401 without a valid token, 403 for a disallowed authenticated identity, and counts for an approved request. A successful request mutates shared data; use it only when ready to persist grouping.

## Messages API checks

See MESSAGES.md for the request/response contract and rollout. Run:

```powershell
dotnet run --project tests/MessageChecks/MessageChecks.csproj --configuration Release
dotnet run --project tests/AuthorizationChecks/AuthorizationChecks.csproj
```

Message checks cover offset normalization, date-boundary inclusion/exclusion, page limits, stable duplicate-timestamp pagination, unbounded ranges, cursor protection/filter binding, empty results, HTTP 400 validation, model index, and Npgsql SQL translation. The executable optionally runs PostgreSQL execution checks when REDFOX_TEST_POSTGRES contains a test connection string. It uses a transaction-local temporary Messages table and rolls back; never put that connection string in committed files or logs. Without it, database execution is explicitly skipped.

Implementation verification: 31 message checks and existing authorization/CORS checks passed. PostgreSQL execution and authenticated browser/Azure retrieval were not run. Docker was unavailable. The migration was generated but not applied. Existing dependency vulnerability/feed warnings remain outside this feature's scope.

After rollout, verify /messages rejects unauthenticated calls with 401, accepts the configured owner through BlueFox with the required scope, and denies other authenticated identities with 403. Verify a known synthetic time range across multiple pages with no duplicates, and invalid input returning 400. Restart the API to load the endpoint; the old running process does not pick up a normal build.

For each session record environment, commit, date, action/command, expected result, actual result, and outstanding issues. Use synthetic fixtures; never save bearer tokens or private messages as evidence.

## Existing evidence

The API built and started under its HTTPS profile during this chat. The user confirmed anonymous greeting, rejection of unauthenticated protected requests, successful Microsoft sign-in followed by direct HTTPS database retrieval, and upload. These are manual observations, not an automated suite or Azure acceptance. Startup also reported an untrusted development certificate and a NuGet vulnerability-feed SSL warning.

## Local acceptance

1. Run dotnet restore and dotnet build --configuration Release. Record warnings separately; an unavailable vulnerability feed is not evidence of dependency safety.
2. Start PostgreSQL, apply reviewed migrations, and start the HTTPS API using README.md.
3. GET https://localhost:7274/hello without a token: expect 200.
4. GET /hello2 and POST /upload without a token, then with an invalid bearer token: expect 401.
5. Start BlueFox at http://localhost:5173 and sign in. Click Hello2. Verify the direct HTTPS request, bearer header, successful preflight where applicable, no 307 redirect, and 200 response. Do not copy tokens into reports.
6. Upload a small synthetic fixture matching the DTO. Verify Imported count, field/timestamp fidelity, and persistence across API restart. Retrieval returns only the latest two messages by timestamp, so older fixtures may not appear.
7. Sign out and confirm signed-out UI; sign in again. Logout alone does not revoke an issued access token.

## Checks to implement

### Hello2 policy regression checks

Run `dotnet run --project tests/AuthorizationChecks/AuthorizationChecks.csproj`. This dependency-free executable exercises the ASP.NET authorization service with synthetic principals: approved owner/client/scope, missing/wrong claims, unauthenticated identities, v1/v2 client claims, mapped claims, and fail-closed configuration. These are policy checks, not real JWT signature validation or browser acceptance.

After restarting the API, verify no/invalid token returns 401 on /hello2. Sign in to BlueFox as the configured owner and confirm Hello2 returns 200. A validated token for another user/client or without the required scope must return 403. Do not weaken issuer/audience checks to manufacture those cases. Real-token and Azure rechecks are pending until performed.

- Wrong-audience, wrong-issuer, expired, and invalid tokens rejected. Hello2, messages, and upload enforce the same owner/client/delegated-scope policy.
- Visible frontend handling of API errors and interaction-required token recovery.
- PostgreSQL-backed import/migration regression tests, supported-format and malformed-input checks, and CI gates.
- Multi-user ownership tests are deferred; do not represent shared storage as isolated.

## Azure acceptance

Repeat sign-in, upload, retrieval, persistence, and sign-out using deployed URLs. Verify the bundle calls the deployed API, exact-origin CORS, deployed redirect bridge registration, delegated authorization, database connectivity, and sanitized server logs. Confirm an unintended account is denied under the chosen single-user access restriction. Record frontend/backend deployed commits. These checks remain pending.

## CORS regression checks

The AuthorizationChecks executable also verifies preflight evaluation and response headers for local and deployed BlueFox with the Authorization header, and rejects unrelated/lookalike origins. After RedFox deployment, verify OPTIONS includes Access-Control-Allow-Origin matching BlueFox, followed by the authenticated GET. CORS does not replace Hello2 authorization.

## Upload authorization

POST /upload now explicitly requires BlueFoxOwner, matching GET /messages. Existing AuthorizationChecks exercise allowed owner/client/scope and missing/wrong claims. After restart/deployment, verify no/invalid token returns 401; validated tokens failing user/client/scope return 403; the configured user through BlueFox can upload. Do not run a successful upload against the shared database without intended test data. Repeated payloads are skipped after the fingerprint migration is applied. Real-token upload acceptance after this change is pending.

## Import fingerprint checks

Run dotnet run --project tests/ImportChecks/ImportChecks.csproj --configuration Release. Default checks cover identity, within-file duplicates, same-time distinctions, media/captions, invalid input, and cancellation. See IMPORTS.md for opt-in PostgreSQL integration checks using a designated test database and temporary random schema. These SQL execution tests remain pending; no live imports or migration were performed during implementation.

## Next conversation response

ConversationChecks covers nonconsecutive IDs, equal-start ID ties, last/only/missing conversations, an entire successor chain, JSON envelope/null serialization, and Npgsql next-ID translation. Optional PostgreSQL handler checks verify current ID, messages, next ID, and empty/last responses. Verify live clients consume response.messages and use the returned nextConversationId for subsequent requests. Real database and browser acceptance remain pending. No shared data was changed.

## Ignore state

ConversationChecks now includes ignore filtering, next-pointer skipping/ties/all-ignored cases, direct ignored access, JSON/defaults/SQL translation, and invalid-ID handling. Optional PostgreSQL checks cover idempotent ignore updates, missing rows, messages/bounds preservation, and grouping that retains ignored state. See IGNORE.md. After applying the migration in the intended environment, test 401/403 authorization, 204 repeated ignore, 404 missing target, list exclusion, and next skipping. Successful ignore requests change shared data; no such requests or migration were executed during implementation.


## Merge checks

The merge-summary regression check translates the production filtered query with Npgsql without opening a database connection. It covers the filter-before-record-projection fix for the reported merge 500. All 16 default MergeChecks passed; real PostgreSQL execution remains skipped without a designated test database.

Run dotnet run --project tests/MergeChecks/MergeChecks.csproj --configuration Release. Default checks cover ID validation, ignored/nonadjacent target rejection, eligible pairs, min/max boundaries, input immutability, lock identity, and response contract. Opt-in PostgreSQL checks are described in MERGE.md; no live SQL merge was performed. After rollout, verify 401/403 protection, 400 invalid pair, 404 missing pair, 409 ignored/nonadjacent/busy conflict, and a synthetic successful merge with correct survivor/counts/next ID. A successful request deletes secondary and changes shared data; do not test against real history without intending that change. Ignore now also returns 409 during another active mutation.

## Conversation tags

Implementation verification: Release build passed; 25 merge/tag checks, 49 conversation checks, 15 authorization checks and 4 CORS checks passed. EF reports no pending model changes after AddConversationTags generation; diff whitespace check passed. NuGet vulnerability-feed access warnings remain. Docker daemon was unavailable and no isolated test connection was configured, so PostgreSQL execution and authenticated HTTP acceptance were not run. The migration has not been applied.

See TAGS.md. MergeChecks includes default name normalization/validation, model uniqueness/cascade rules and Npgsql query translation. Opt-in isolated PostgreSQL tests cover assignment idempotence, duplicate names, deletion cascades, merge union/deduplication, mutation locks and tag rollback. Live PostgreSQL execution and real-token endpoint acceptance remain pending; no shared migration/data changes were made. After migration and restart, verify every tag route rejects missing/invalid tokens (401) and disallowed authenticated claims (403), then use synthetic tags to check documented statuses and merge preservation. Existing dependency vulnerability/feed warnings remain unresolved.

## Tags in conversation summaries

ConversationChecks now covers tags on list summaries, empty arrays, ignored exclusion, preserved ordering/counts, tag sorting and camelCase JSON, plus Npgsql translation of the bulk join. Opt-in PostgreSQL checks call the real handler with a command interceptor and assert exactly two SELECTs for both 2 and 102 conversations; test additions are rolled back in the isolated schema. These database execution checks remain pending without REDFOX_TEST_POSTGRES. No shared database reads/writes or migration were performed. BlueFox was not changed. After restart/deployment, verify an authenticated GET /conversations returns tags: [{id,name}] for every row and [] for untagged rows. Existing merge/message-detail responses remain unchanged.
