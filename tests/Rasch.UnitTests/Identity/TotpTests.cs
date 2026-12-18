using System.Text;
using Rasch.Identity.Security;
using Shouldly;

namespace Rasch.UnitTests.Identity;

public sealed class TotpTests
{
    private static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Compute_MatchesRfc6238Sha1Vectors(long unixSeconds, string expected)
    {
        Totp.Compute(RfcSecret, unixSeconds / Totp.StepSeconds, digits: 8).ShouldBe(expected);
    }

    [Fact]
    public void Verify_AcceptsCurrentAndAdjacentSteps()
    {
        byte[] secret = Totp.GenerateSecret();
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        long step = Totp.TimeStepAt(now);

        Totp.Verify(secret, Totp.Compute(secret, step), now, lastUsedStep: 0).ShouldBe(step);
        Totp.Verify(secret, Totp.Compute(secret, step - 1), now, 0).ShouldBe(step - 1);
        Totp.Verify(secret, Totp.Compute(secret, step + 1), now, 0).ShouldBe(step + 1);
    }

    [Fact]
    public void Verify_RejectsCodesOutsideTheWindow()
    {
        byte[] secret = Totp.GenerateSecret();
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        long step = Totp.TimeStepAt(now);

        Totp.Verify(secret, Totp.Compute(secret, step - 2), now, 0).ShouldBeNull();
        Totp.Verify(secret, Totp.Compute(secret, step + 2), now, 0).ShouldBeNull();
    }

    [Fact]
    public void Verify_RejectsReplayOfAnAlreadyUsedStep()
    {
        byte[] secret = Totp.GenerateSecret();
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        long step = Totp.TimeStepAt(now);

        Totp.Verify(secret, Totp.Compute(secret, step), now, lastUsedStep: step).ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public void Verify_RejectsMalformedCodes(string? code)
    {
        Totp.Verify(Totp.GenerateSecret(), code, DateTimeOffset.UtcNow, 0).ShouldBeNull();
    }

    [Fact]
    public void Base32_RoundTrips()
    {
        byte[] secret = Totp.GenerateSecret();
        Totp.FromBase32(Totp.ToBase32(secret)).ShouldBe(secret);
    }

    [Fact]
    public void Base32_MatchesRfc4648Vector()
    {
        Totp.ToBase32(Encoding.ASCII.GetBytes("foobar")).ShouldBe("MZXW6YTBOI");
    }

    [Fact]
    public void BuildUri_IsAStandardOtpauthUri()
    {
        string uri = Totp.BuildUri("Rasch", "ada@example.com", Encoding.ASCII.GetBytes("foobar"));
        uri.ShouldBe("otpauth://totp/Rasch:ada%40example.com?secret=MZXW6YTBOI&issuer=Rasch&algorithm=SHA1&digits=6&period=30");
    }
}
