using System.Buffers.Binary;
using System.Security.Cryptography;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace AutoCare360.Infrastructure.Security;

public sealed class FrameworkAccountPasswords : IAccountPasswords
{
    private readonly PasswordHasher<UserAccount> hasher = new(Options.Create(new PasswordHasherOptions
    {
        IterationCount = 220_000
    }));
    private readonly UserAccount dummy = new(Guid.NewGuid(), "placeholder", "Placeholder");
    private readonly Lazy<string> dummyHash;

    public FrameworkAccountPasswords() =>
        dummyHash = new(() => hasher.HashPassword(dummy, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));

    public string Hash(UserAccount account, string password) => hasher.HashPassword(account, password);

    public PasswordCheck Verify(UserAccount account, string hash, string password)
    {
        if (!IsSupported(hash))
        {
            VerifyDummy(password);
            return PasswordCheck.Failed;
        }
        return hasher.VerifyHashedPassword(account, hash, password) switch
        {
            PasswordVerificationResult.Success => PasswordCheck.Verified,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordCheck.UpgradeRequired,
            _ => PasswordCheck.Failed
        };
    }

    public void VerifyDummy(string password) => hasher.VerifyHashedPassword(dummy, dummyHash.Value, password);

    private static bool IsSupported(string hash)
    {
        if (hash.Length > 512) return false;
        Span<byte> decoded = stackalloc byte[384];
        if (!Convert.TryFromBase64String(hash, decoded, out var length) || length == 0) return false;
        if (decoded[0] == 0) return length == 49; // ASP.NET Identity V2.
        if (decoded[0] != 1 || length < 45) return false; // ASP.NET Identity V3.
        var prf = BinaryPrimitives.ReadUInt32BigEndian(decoded[1..]);
        var iterations = BinaryPrimitives.ReadUInt32BigEndian(decoded[5..]);
        var salt = BinaryPrimitives.ReadUInt32BigEndian(decoded[9..]);
        return prf <= 2 && iterations is > 0 and <= 1_000_000 && salt >= 16 && salt <= length - 29;
    }
}

public sealed class ChallengeSecrets : IChallengeSecrets
{
    public ChallengeSecret Create()
    {
        var value = RandomNumberGenerator.GetBytes(32);
        return new ChallengeSecret(WebEncoders.Base64UrlEncode(value), SHA256.HashData(value));
    }

    public bool Matches(string secret, byte[] verifier)
    {
        if (secret is not { Length: 43 } || verifier.Length != 32) return false;
        try
        {
            var value = WebEncoders.Base64UrlDecode(secret);
            return value.Length == 32 && WebEncoders.Base64UrlEncode(value) == secret &&
                CryptographicOperations.FixedTimeEquals(SHA256.HashData(value), verifier);
        }
        catch (FormatException) { return false; }
    }
}
