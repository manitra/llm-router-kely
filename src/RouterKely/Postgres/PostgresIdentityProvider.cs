using System.Data;
using Npgsql;
using RouterKely.Core.Identity;

namespace RouterKely.Postgres;

/// <summary>
/// Users and keys in PostgreSQL, written in the same transaction as the configuration they belong
/// to. The mutation is applied by the shared rule and persisted as the resulting rows, so the API
/// behaves exactly like the file store.
/// </summary>
public sealed class PostgresIdentityProvider(PostgresConfigurationStore store, ILogger logger) : IIdentityProvider
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask<IdentitySnapshot> LoadAsync(CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = await store.DataSource.OpenConnectionAsync(cancellationToken);
        await using (connection.ConfigureAwait(false))
        {
            return await ConfigurationRows.ReadIdentitiesAsync(connection, transaction: null, cancellationToken);
        }
    }

    public async ValueTask<IdentitySnapshot> ApplyAsync(
        IdentityMutation mutation,
        long expectedVersion,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            NpgsqlConnection connection = await store.DataSource.OpenConnectionAsync(cancellationToken);
            await using (connection.ConfigureAwait(false))
            {
                NpgsqlTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                await using (transaction.ConfigureAwait(false))
                {
                    // One lock for the configuration and the identities: an administrator saving
                    // either one serializes against the other and never loses an edit.
                    await ConfigurationRows.LockAsync(connection, transaction, cancellationToken);
                    IdentitySnapshot current = await ConfigurationRows.ReadIdentitiesAsync(connection, transaction, cancellationToken);
                    if (current.Version != expectedVersion)
                        throw new InvalidOperationException("The identity snapshot changed. Reload and retry.");

                    IdentitySnapshot updated = IdentityMutations.Apply(current, mutation);
                    await ConfigurationRows.WriteIdentitiesAsync(connection, transaction, updated, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    logger.LogInformation("Identity change committed");
                    return updated;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
