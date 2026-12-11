# Foxx roadmap

## Baseline

Conversation tags are implemented with normalized unique names, a composite-key assignment table, protected management APIs and transactional union during merge. AddConversationTags must be applied before deployment. GET /conversations includes tags using two bulk queries rather than per-conversation queries. BlueFox list display, tag-based filtering and AI assignment metadata remain separate work. See TAGS.md.

The reported merge-response query translation failure is fixed by filtering entities before summary projection. Npgsql translation is now covered in default MergeChecks; live database acceptance remains pending.

Explicit next-visible conversation merge is implemented in RedFox, with transactional move/boundary update/secondary deletion and shared assignment/ignore locking. No migration or BlueFox merge UI is included. Live PostgreSQL acceptance remains pending; see MERGE.md.

Ignore state and its authenticated PUT endpoint are implemented. List/next browsing excludes ignored conversations; direct detail access reports isIgnored. AddConversationIgnore migration and real database acceptance remain pending; BlueFox controls and un-ignore are future work. See IGNORE.md.

Conversation-message responses now include conversationId, messages, and nextConversationId (null at the end). The next ID follows StartedAt ASC, Id ASC and is recalculated on every request. This breaks the old plain-array response; BlueFox parsing and Load next behavior remain separate work. No migration is required.

GET /conversations/{id}/messages now returns all messages in one conversation oldest first, with the existing message DTO and authorization policy. No pagination or migration is introduced; general /messages remains unchanged. BlueFox integration is separate future work.

GET /conversations and the BlueFox conversation list now return/display all summaries oldest first with UTC-to-local display and database-calculated message counts. No pagination or new migration is introduced. Browser acceptance after deployment is pending.

Conversation assignment is implemented via POST /conversations/assign with the one-hour gap rule, existing-conversation reuse, and conservative bridge handling. The nullable message relationship/migration and regression checks are included. Migration application, live execution, and any BlueFox conversation UI remain separate steps; see CONVERSATIONS.md.

Text import fingerprint deduplication, validation, and response counts are implemented. The backfill/unique-index migration and opt-in PostgreSQL integration checks remain pending execution. See IMPORTS.md.

A basic Conversations model defines only Id, StartedAt, and EndedAt (UTC). The user reported applying its initial migration. Message assignments and grouping are now implemented as described above; labels and split/merge/move operations remain future work.

GET /messages now provides authorized UTC date-range filtering and bounded keyset pagination, with a composite-index migration and regression checks. See MESSAGES.md. Migration application, live database/browser acceptance, and BlueFox reader UI remain pending.

Hello2 now has an explicit owner, client, and delegated-scope policy. Real-token browser acceptance must be repeated after restart. Upload now uses the same owner/client/scope policy as /messages.

RedFox: .NET 10, Microsoft.Identity.Web, EF Core 9, PostgreSQL 16. BlueFox: React/Vite/MSAL. Local sign-in, direct HTTPS authenticated retrieval, and upload are user-confirmed. Azure workflows exist; deployed operation is unverified.

## 1. Reliable single-user foundation

Maintain project instructions and repeatable setup/verification. Consolidate duplicate CORS, configure HTTPS/origins explicitly, enforce the delegated API scope, centralize authenticated frontend requests, improve token/API error recovery, remove full authentication-result logging, and verify import fidelity using synthetic fixtures. Add focused tests and CI checks.

Acceptance: a fresh setup follows the runbooks and passes local verification with recorded evidence.

## 2. Azure operation: immediate deployment priority

Replace hardcoded API/identity configuration with environment configuration. Verify real registrations, consent, redirect URLs, intended-account restriction, hosting runtime/settings, PostgreSQL access, controlled migrations, build reproducibility, smoke checks, and rollback procedure.

Acceptance: deployed sign-in, authenticated upload/retrieval, persistence, and unintended-account rejection pass with recorded deployed commits.

## 3. Import and reader usability

Define supported exports, improve validation/errors and repeat-import behavior, persist conversation metadata, then add browsing and search.

## 4. AI exploration

Add analysis with source references and explicit data/cost handling after the foundation works reliably.

## Deferred: multi-user ownership

Before enabling multiple users, derive stable ownership from validated Entra tenant/object claims, model owned conversations/messages, enforce reads and writes, review migration of ownerless data, and add two-user isolation tests. Never assign existing data automatically to the next person who signs in. This is deferred work, not current scope.

CORS consolidation is implemented: one policy permits local BlueFox and its exact deployed origin. Azure browser acceptance after redeployment remains pending.
