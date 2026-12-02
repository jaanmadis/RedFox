# Verification process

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

- Wrong-audience, wrong-issuer, expired, and invalid tokens rejected. Valid tokens lacking required delegated scope receive 403 once explicit scope policy is implemented.
- Visible frontend handling of API errors and interaction-required token recovery.
- PostgreSQL-backed import/migration regression tests, supported-format and malformed-input checks, and CI gates.
- Multi-user ownership tests are deferred; do not represent shared storage as isolated.

## Azure acceptance

Repeat sign-in, upload, retrieval, persistence, and sign-out using deployed URLs. Verify the bundle calls the deployed API, exact-origin CORS, deployed redirect bridge registration, delegated authorization, database connectivity, and sanitized server logs. Confirm an unintended account is denied under the chosen single-user access restriction. Record frontend/backend deployed commits. These checks remain pending.
