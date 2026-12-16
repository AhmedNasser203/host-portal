using HostPortal.Security.TrustedHeaders;

namespace HostPortal.UnitTests;

public class TrustedHeaderSignerTests
{
    private const string Secret = "unit-test-secret-0123456789-abcdefghij";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly GatewayIdentity Identity = new("system-b", "user-1", "Alice", "alice@example.test", ["b", "a"]);

    private static bool Verify(GatewayIdentity identity, string signature, DateTimeOffset? now = null, string secret = Secret) =>
        TrustedHeaderSigner.Verify(identity, Now.ToUnixTimeSeconds(), signature, secret, now ?? Now, TimeSpan.FromSeconds(60));

    [Fact]
    public void A_fresh_signature_verifies_and_role_order_does_not_matter()
    {
        var signature = TrustedHeaderSigner.Sign(Identity, Now, Secret);
        Assert.True(Verify(Identity with { Roles = ["a", "b"] }, signature));
    }

    [Theory]
    [InlineData("user-2", "Alice", "system-b")]
    [InlineData("user-1", "Mallory", "system-b")]
    [InlineData("user-1", "Alice", "system-a")]
    public void Any_changed_field_breaks_the_signature(string userId, string name, string systemId)
    {
        var signature = TrustedHeaderSigner.Sign(Identity, Now, Secret);
        Assert.False(Verify(Identity with { UserId = userId, UserName = name, SystemId = systemId }, signature));
    }

    [Fact]
    public void An_added_role_breaks_the_signature()
    {
        var signature = TrustedHeaderSigner.Sign(Identity, Now, Secret);
        Assert.False(Verify(Identity with { Roles = ["a", "b", "portal-admin"] }, signature));
    }

    [Fact]
    public void Old_signatures_wrong_secrets_and_garbage_are_rejected()
    {
        var signature = TrustedHeaderSigner.Sign(Identity, Now, Secret);
        Assert.False(Verify(Identity, signature, now: Now.AddMinutes(5)));
        Assert.False(Verify(Identity, signature, secret: "another-secret-another-secret-123"));
        Assert.False(Verify(Identity, "not base64!"));
    }
}
