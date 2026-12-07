using System.Security.Cryptography;
using System.Text;

namespace CargoHUB.Security;

public static class ApiKeyHasher
{
    // SHA-256 as lowercase hex. The same key always gives the same hash, so a key can be
    // looked up by its hash without the key itself being stored.
    public static string Hash(string apiKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
}
