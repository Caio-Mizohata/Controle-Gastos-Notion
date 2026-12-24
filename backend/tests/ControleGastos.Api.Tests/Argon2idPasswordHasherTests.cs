using ControleGastos.Api.Common.Security;
using Konscious.Security.Cryptography;

namespace ControleGastos.Api.Tests;

public sealed class Argon2idPasswordHasherTests
{
    private readonly Argon2idPasswordHasher _hasher = new();

    [Fact]
    public async Task Hash_UsesOwaspParametersAndUniqueSalt()
    {
        var first = await _hasher.HashAsync("uma senha qualquer");
        var second = await _hasher.HashAsync("uma senha qualquer");

        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", first);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task Verify_AcceptsOnlyTheRightPassword()
    {
        var hash = await _hasher.HashAsync("coração de estudante");

        Assert.True(await _hasher.VerifyAsync("coração de estudante", hash));
        Assert.False(await _hasher.VerifyAsync("Coração de estudante", hash));
        Assert.False(await _hasher.VerifyAsync("", hash));
    }

    [Fact]
    public void Library_MatchesRfc9106TestVector()
    {
        // RFC 9106, section 5.3 (Argon2id).
        using var argon2 = new Argon2id(Enumerable.Repeat((byte)1, 32).ToArray())
        {
            Salt = Enumerable.Repeat((byte)2, 16).ToArray(),
            KnownSecret = Enumerable.Repeat((byte)3, 8).ToArray(),
            AssociatedData = Enumerable.Repeat((byte)4, 12).ToArray(),
            MemorySize = 32,
            Iterations = 3,
            DegreeOfParallelism = 4,
        };

        Assert.Equal(
            "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659",
            Convert.ToHexStringLower(argon2.GetBytes(32)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("texto puro")]
    [InlineData("$argon2i$v=19$m=19456,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("$argon2id$v=19$m=19456,t=2,p=1$***$***")]
    [InlineData("$argon2id$v=19$m=19456,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA$")]
    [InlineData("$argon2id$v=19$m=999999999,t=2,p=1$AAAAAAAAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("$argon2id$v=19$m=0,t=0,p=0$AAAAAAAAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Verify_RejectsMalformedHashes(string encoded) =>
        Assert.False(await _hasher.VerifyAsync("senha", encoded));

    [Fact]
    public void PasswordPolicy_ChecksLengthAndCommonPasswords()
    {
        Assert.NotNull(PasswordPolicy.Validate(null));
        Assert.NotNull(PasswordPolicy.Validate("curta12"));
        Assert.NotNull(PasswordPolicy.Validate(new string('x', 129)));
        Assert.NotNull(PasswordPolicy.Validate("Password1"));
        Assert.Null(PasswordPolicy.Validate("girassol no telhado"));
        Assert.Null(PasswordPolicy.Validate(new string('x', 128)));
    }
}
