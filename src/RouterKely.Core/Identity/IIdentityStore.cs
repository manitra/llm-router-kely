namespace RouterKely.Core.Identity;

/// <summary>
/// Reads the identity snapshot inside the transaction the caller already opened, so a composition
/// root loads the identities together with the configuration it validates them against.
/// </summary>
public interface IIdentityStore
{
    ValueTask<IdentitySnapshot> ReadAsync(CancellationToken cancellationToken);
}
