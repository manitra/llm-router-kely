using RouterKely.Configuration;
using RouterKely.Core.Identity;
using RouterKely.Core.Statistics;

namespace RouterKely.Core.Storage;

/// <summary>
/// Where the running configuration lives. The file implementation keeps the original behaviour; the
/// database implementation makes every replica read the same rows, so a change reaches all of them.
/// </summary>
/// <remarks>
/// Nothing here is on the request path: a replica reads its configuration once at startup and again
/// only when <see cref="GetVersionAsync"/> says it changed.
/// </remarks>
public interface IConfigurationStore
{
    /// <summary>
    /// The saved configuration, validated and with its environment references expanded. With
    /// <paramref name="seedFile"/> the store falls back to that file when it holds no configuration
    /// yet; the database implementation also writes the file's models, prices and secrets into its
    /// new rows, so the first start of a database is the last file it ever needs.
    /// </summary>
    ValueTask<ConfigurationEnvelope> LoadAsync(string? seedFile, CancellationToken cancellationToken);

    /// <summary>
    /// Applies an edit and returns the configuration now in effect. A change that would not start is
    /// rejected here, and the previously running configuration is left untouched.
    /// </summary>
    ValueTask<ConfigurationEnvelope> SaveAsync(Func<RouterConfiguration, RouterConfiguration> edit, CancellationToken cancellationToken);

    /// <summary>
    /// Identities are written together with the configuration they belong to, so the store owns how
    /// and when they are persisted.
    /// </summary>
    IIdentityProvider Identities { get; }

    /// <summary>
    /// A constant of the backing store (its version row, the last write time of its file). When it
    /// changes, a replica reloads. Cheap, polled by a background watcher, never on a request.
    /// </summary>
    ValueTask<long> GetVersionAsync(CancellationToken cancellationToken);

    /// <summary>Durable usage, or <see langword="null"/> when usage stays in memory only.</summary>
    IStatisticsProvider? Usage { get; }
}

/// <summary>A configuration and the version it was read at.</summary>
public sealed record ConfigurationEnvelope(
    RouterConfiguration Configuration,
    long Version,
    IReadOnlyList<IdentityUser>? Users = null,
    IReadOnlyList<IdentityKey>? Keys = null);
