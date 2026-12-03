using System.Data;
using Npgsql;
using RouterKely.Configuration;
using RouterKely.Core.Identity;
using RouterKely.Core.Statistics;
using RouterKely.Core.Storage;

namespace RouterKely.Postgres;

/// <summary>
/// The running configuration in PostgreSQL: one row per concern, one scalar per column, and one
/// version row every save bumps. A replica reads it once at startup and again only when the version
/// changes, so no request ever touches the database for its configuration.
/// </summary>
public sealed class PostgresConfigurationStore : IConfigurationStore
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresConfigurationStore(NpgsqlDataSource dataSource, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        Identities = new PostgresIdentityProvider(this, logger);
        Usage = new PostgresStatisticsProvider(dataSource, logger);
    }

    internal NpgsqlDataSource DataSource => _dataSource;

    /// <summary>
    /// The configuration this process is already running. A seed fills what the rows lack; it never
    /// changes a listening address, because the listener is bound once, before the store is read.
    /// </summary>
    internal RouterConfiguration? Current { get; set; }

    public IIdentityProvider Identities { get; }

    public IStatisticsProvider Usage { get; }

    public async ValueTask<ConfigurationEnvelope> LoadAsync(string? seedFile, CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using (connection.ConfigureAwait(false))
        {
            return await LoadAsync(connection, seedFile, cancellationToken);
        }
    }

    public async Task<ConfigurationEnvelope> LoadAsync(
        NpgsqlConnection connection,
        string? seedFile,
        CancellationToken cancellationToken)
    {
        NpgsqlTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await using (transaction.ConfigureAwait(false))
        {
            long version = await ConfigurationRows.ReadVersionAsync(connection, transaction, cancellationToken);
            (StoredConfiguration? stored, IdentitySnapshot? identities) = await ConfigurationRows.ReadAsync(connection, transaction, cancellationToken);
            if (stored is null || identities is null)
            {
                if (seedFile is null)
                    throw new InvalidOperationException(
                        "The router configuration table is empty and no configuration file was given to seed it from.");

                // First start of a database: the file is read as the original startup read it, and
                // written once. Every later start reads the rows and never the file again. The
                // listener already comes from those rows, so the template must not move it back to
                // whatever address the file names.
                stored = StoredConfigurationMapper.FromRuntime(LocalConfigurationFile.LoadSeed(seedFile).RouterKely);
                stored.ListenUrl = Current?.ListenUrl ?? stored.ListenUrl;
                identities = await ConfigurationRows.ReadIdentitiesAsync(connection, transaction, cancellationToken);
                stored.Validate();
                await ConfigurationRows.WriteAsync(connection, transaction, stored, identities, cancellationToken);
                version = (await ConfigurationRows.LockAsync(connection, transaction, cancellationToken)) + 1;
            }

            await transaction.CommitAsync(cancellationToken);
            return new ConfigurationEnvelope(stored!.ToRuntime(), version, identities!.Users, identities.Keys);
        }
    }

    public async ValueTask<ConfigurationEnvelope> SaveAsync(
        Func<RouterConfiguration, RouterConfiguration> edit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edit);
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using (connection.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await using (transaction.ConfigureAwait(false))
            {
                // The lock makes two administrators saving at the same time serialize instead of
                // both reading the same base row and losing one of the two edits.
                long baseVersion = await ConfigurationRows.LockAsync(connection, transaction, cancellationToken);
                (StoredConfiguration? stored, IdentitySnapshot? identities) = await ConfigurationRows.ReadAsync(connection, transaction, cancellationToken);
                if (stored is null || identities is null)
                    throw new InvalidOperationException("The router configuration table is empty; restart the router to seed it.");

                StoredConfiguration next = StoredConfigurationMapper.FromRuntime(edit(stored.ToRuntime()));
                next.Validate();
                await ConfigurationRows.WriteAsync(connection, transaction, next, identities, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new ConfigurationEnvelope(next.ToRuntime(), baseVersion + 1, identities.Users, identities.Keys);
            }
        }
    }

    /// <summary>One indexed primary-key read: what the background watcher polls.</summary>
    public async ValueTask<long> GetVersionAsync(CancellationToken cancellationToken)
    {
        NpgsqlConnection connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using (connection.ConfigureAwait(false))
        {
            return await ConfigurationRows.ReadVersionAsync(connection, transaction: null, cancellationToken);
        }
    }
}
