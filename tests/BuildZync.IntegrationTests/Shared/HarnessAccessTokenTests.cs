using System.Security.Cryptography;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Infrastructure.Identity;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Shared")]
public class HarnessAccessTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Harness_tokens_honor_signature_audience_issuer_expiry_revocation_and_version()
    {
        using var rsa = RSA.Create(2048);
        using var other = RSA.Create(2048);
        var token = HarnessAccessTokenIssuer.Issue(rsa, "https://buildzync.test", "buildzync-api", "usr_1", "ProjectOwner", 1, "ses_1", Now.AddMinutes(-1), Now.AddMinutes(5));

        Assert.Equal(HarnessTokenStatus.Active, HarnessAccessTokenIssuer.Validate(token, rsa, "https://buildzync.test", "buildzync-api", 1, false, "Active", Now));
        Assert.Equal(HarnessTokenStatus.InvalidSignature, HarnessAccessTokenIssuer.Validate(token, other, "https://buildzync.test", "buildzync-api", 1, false, "Active", Now));
        Assert.Equal(HarnessTokenStatus.InvalidAudience, HarnessAccessTokenIssuer.Validate(token, rsa, "https://buildzync.test", "other-api", 1, false, "Active", Now));
        Assert.Equal(HarnessTokenStatus.InvalidIssuer, HarnessAccessTokenIssuer.Validate(token, rsa, "https://evil.test", "buildzync-api", 1, false, "Active", Now));
        Assert.Equal(HarnessTokenStatus.TokenVersionMismatch, HarnessAccessTokenIssuer.Validate(token, rsa, "https://buildzync.test", "buildzync-api", 2, false, "Active", Now));
        Assert.Equal(HarnessTokenStatus.Revoked, HarnessAccessTokenIssuer.Validate(token, rsa, "https://buildzync.test", "buildzync-api", 1, true, "Active", Now));
        Assert.Equal(HarnessTokenStatus.AccountBlocked, HarnessAccessTokenIssuer.Validate(token, rsa, "https://buildzync.test", "buildzync-api", 1, false, "Suspended", Now));

        var expired = HarnessAccessTokenIssuer.Issue(rsa, "https://buildzync.test", "buildzync-api", "usr_1", "ProjectOwner", 1, "ses_1", Now.AddMinutes(-10), Now.AddMinutes(-1));
        Assert.Equal(HarnessTokenStatus.Expired, HarnessAccessTokenIssuer.Validate(expired, rsa, "https://buildzync.test", "buildzync-api", 1, false, "Active", Now));
        Assert.False(SessionProductionGate.IssuanceApproved);
    }
}
