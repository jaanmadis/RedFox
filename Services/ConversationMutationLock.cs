using Microsoft.EntityFrameworkCore;
using RedFox.Data;

namespace RedFox.Services;

public static class ConversationMutationLock
{
    // Shared across assignment, merge, and ignore, including different API instances.
    public const long Key = 7349561201;

    public static Task<bool> TryAcquireAsync(RedFoxDbContext db, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({Key}) AS \"Value\"")
            .SingleAsync(cancellationToken);

    public static Task LockTablesAsync(RedFoxDbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            "LOCK TABLE \"Messages\", \"Conversations\" IN SHARE ROW EXCLUSIVE MODE", cancellationToken);
}
