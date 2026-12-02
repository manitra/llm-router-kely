namespace RouterKely.Core.Identity;

/// <summary>
/// The one definition of what an identity mutation means. Every store applies it in memory and only
/// decides how to persist the result, so a file and a database cannot drift apart.
/// </summary>
public static class IdentityMutations
{
    public static IdentitySnapshot Apply(IdentitySnapshot snapshot, IdentityMutation mutation) => mutation switch
    {
        AddUserMutation add => snapshot with
        {
            Version = snapshot.Version + 1,
            Users = [.. snapshot.Users, add.User]
        },
        UpdateUserMutation update => snapshot.Users.Any(user => user.Id == update.User.Id)
            ? snapshot with
            {
                Version = snapshot.Version + 1,
                Users = snapshot.Users
                    .Select(user => user.Id == update.User.Id ? update.User : user)
                    .ToArray()
            }
            : throw new InvalidOperationException("User not found."),
        AddKeyMutation add => snapshot with
        {
            Version = snapshot.Version + 1,
            Keys = [.. snapshot.Keys, add.Key]
        },
        RevokeKeyMutation revoke => snapshot with
        {
            Version = snapshot.Version + 1,
            Keys = snapshot.Keys
                .Select(key => key.Id == revoke.KeyId ? key with { Enabled = false } : key)
                .ToArray()
        },
        _ => throw new ArgumentOutOfRangeException(nameof(mutation))
    };
}
