# RedFox engineering instructions

Foxx is a personal conversation-history reader. RedFox is the .NET API; BlueFox is its React frontend in the separate C:\Dev\BlueFox\bluefox repository.

- Current scope: single-user. Prioritize working local and Azure authentication, authorization, authenticated API calls, imports, and database access.
- Multi-user isolation is deferred. Messages have no owner; authentication gates shared data. Do not claim isolation exists.
- Read README.md, docs/ROADMAP.md, and docs/VERIFICATION.md before changing configuration or behavior. Keep them accurate as implementation changes.
- Preserve unrelated work. Do not commit, push, deploy, or modify Azure resources without authorization. Pushing main triggers deployment.
- Never commit credentials, tokens, or private conversation exports. Use synthetic fixtures and review untracked data before staging. Do not log full authentication results or conversation contents.
- Do not weaken token validation or make private endpoints anonymous to resolve configuration issues.
- Run checks appropriate to the change; add focused regression tests for meaningful behavior/security changes. Report passed, failed, and unrun checks separately. Manual reports are not automated evidence.
- Run authenticated frontend calls directly over HTTPS; HTTP-to-HTTPS redirects can strip Authorization across origins.

Commands from this repository: dotnet restore; dotnet build --configuration Release; docker compose up -d postgres; dotnet ef database update (requires compatible EF CLI); dotnet run --launch-profile https.
