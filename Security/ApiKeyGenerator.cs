using System.Buffers.Text;
using System.Security.Cryptography;

namespace CargoHUB.Security;

public static class ApiKeyGenerator
{
    // 32 random bytes as base64url: 43 characters that are safe in a header, without padding.
    // Long and random enough that the unsalted SHA-256 of ApiKeyHasher cannot be reversed.
    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}
