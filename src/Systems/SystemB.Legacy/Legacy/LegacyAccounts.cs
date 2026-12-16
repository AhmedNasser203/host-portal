using Microsoft.AspNetCore.Identity;

namespace SystemB.Legacy.Legacy;

/// <summary>An account in System B's own user table. Legacy code only knows these account numbers.</summary>
public sealed record LegacyAccount(string Number, string Login, string DisplayName, string Email, string PasswordHash);

public static class LegacyClaimTypes
{
    public const string AccountNumber = "legacy_account";
    public const string SignedInVia = "signed_in_via";
}

/// <summary>
/// System B's local accounts. Portal users are linked to a local account by email, which is how the gateway's
/// identity is translated into an identity the legacy code understands.
/// </summary>
public sealed class LegacyAccountDirectory
{
    private static readonly PasswordHasher<LegacyAccount> Hasher = new();
    private readonly List<LegacyAccount> _accounts;

    public LegacyAccountDirectory()
    {
        // Demo data. A real legacy system already has this table.
        _accounts =
        [
            Create("B-1001", "alice.b", "Alice (legacy)", "alice@host-portal.local", "Legacy1!"),
            Create("B-1002", "bob.b", "Bob (legacy)", "bob@host-portal.local", "Legacy1!"),
        ];
    }

    public LegacyAccount? FindByEmail(string? email) =>
        email is null ? null : _accounts.FirstOrDefault(a => string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase));

    public LegacyAccount? FindByNumber(string number) => _accounts.FirstOrDefault(a => a.Number == number);

    public LegacyAccount? ValidatePassword(string login, string password)
    {
        var account = _accounts.FirstOrDefault(a => string.Equals(a.Login, login, StringComparison.OrdinalIgnoreCase));
        return account is not null && Hasher.VerifyHashedPassword(account, account.PasswordHash, password) != PasswordVerificationResult.Failed
            ? account
            : null;
    }

    private static LegacyAccount Create(string number, string login, string name, string email, string password)
    {
        var account = new LegacyAccount(number, login, name, email, string.Empty);
        return account with { PasswordHash = Hasher.HashPassword(account, password) };
    }
}
