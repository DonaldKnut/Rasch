using Rasch.Identity.Contracts;
using Rasch.Identity.Security;
using Rasch.SharedKernel.Results;
using Shouldly;

namespace Rasch.UnitTests.Identity;

public sealed class CredentialPolicyTests
{
    [Theory]
    [InlineData("short")]
    [InlineData("password1234")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    [InlineData("ababababababab")]
    [InlineData("my-adaobi-passphrase")]
    public void PasswordPolicy_RejectsWeakPasswords(string password)
    {
        Result result = PasswordPolicy.Validate(password, "adaobi@example.com");
        result.IsFailure.ShouldBeTrue();
        result.Error!.Code.ShouldBe(IdentityErrorCodes.WeakPassword);
    }

    [Fact]
    public void PasswordPolicy_RejectsOverlongPasswords()
    {
        PasswordPolicy.Validate(new string('x', 64) + new string('y', 65), "a@example.com").IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void PasswordPolicy_AcceptsLongPassphrases()
    {
        PasswordPolicy.Validate("correct horse battery staple", "adaobi@example.com").IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("  Ada@Example.COM ", "ada@example.com")]
    [InlineData("ada@example.com", "ada@example.com")]
    public void EmailAddress_NormalizesCaseAndWhitespace(string input, string expected)
    {
        EmailAddress.Normalize(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("ada@localhost")]
    [InlineData("Ada <ada@example.com>")]
    public void EmailAddress_RejectsInvalidAddresses(string? input)
    {
        EmailAddress.Normalize(input).ShouldBeNull();
    }

    [Fact]
    public void SecretTokens_AreUniquePrefixedAndHashedDeterministically()
    {
        string first = SecretTokens.Generate(SecretTokens.TestKeyPrefix);
        string second = SecretTokens.Generate(SecretTokens.TestKeyPrefix);

        first.ShouldStartWith("rk_test_");
        first.ShouldNotBe(second);
        first.Length.ShouldBe("rk_test_".Length + 43);
        SecretTokens.Hash(first).ShouldBe(SecretTokens.Hash(first));
        SecretTokens.Hash(first).Length.ShouldBe(64);
        SecretTokens.Hash(first).ShouldNotBe(SecretTokens.Hash(second));
    }

    [Fact]
    public void RecoveryCodes_HaveTheDocumentedShapeAndNormalize()
    {
        string code = SecretTokens.GenerateRecoveryCode();
        code.Length.ShouldBe(11);
        code[5].ShouldBe('-');
        SecretTokens.NormalizeRecoveryCode($"  {code.ToUpperInvariant()} ").ShouldBe(code);
    }
}
