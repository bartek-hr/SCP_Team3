using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CargoHUB.Security;

// Encrypts personal data before it is written to the database (AES-256-GCM).
// The API still reads and returns the plain value, so request and response bodies do not change.
public static class PersonalDataCipher
{
    public const string EnvironmentVariable = "CARGOHUB_ENCRYPTION_KEY";

    // Marks a stored value as encrypted. A value without it is still plain text.
    public const string Prefix = "enc:v1:";

    private const int NonceSize = 12;
    private const int TagSize = 16;

    // Only for local development and tests. Production must set the environment variable,
    // see Configure.
    private static readonly byte[] DevelopmentKey =
        SHA256.HashData("CargoHUB development key - never use in production"u8);

    private static byte[] _key = DevelopmentKey;

    // EF applies this to the columns that hold personal data (see CargoHubDbContext).
    public static readonly ValueConverter<string, string> Converter = new(
        value => Encrypt(value),
        stored => Decrypt(stored));

    // Reads the key at startup. Outside Development a missing key stops the application,
    // so production data is never written with the development key.
    public static void Configure(string? base64Key, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            if (!isDevelopment)
            {
                throw new InvalidOperationException(
                    $"Environment variable {EnvironmentVariable} is not set. It must hold a base64 " +
                    "key of 32 bytes, for example the output of 'openssl rand -base64 32'.");
            }

            _key = DevelopmentKey;
            return;
        }

        UseKey(base64Key);
    }

    public static void UseKey(string base64Key)
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"{EnvironmentVariable} is not valid base64.");
        }

        if (key.Length != 32)
        {
            throw new InvalidOperationException($"{EnvironmentVariable} must be 32 bytes, but is {key.Length}.");
        }

        _key = key;
    }

    public static void UseDevelopmentKey() => _key = DevelopmentKey;

    public static bool IsEncrypted(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Encrypt(string value)
    {
        byte[] plain = Encoding.UTF8.GetBytes(value);
        // Stored as nonce + tag + ciphertext. A fresh nonce per value means equal values
        // do not produce equal ciphertexts.
        byte[] output = new byte[NonceSize + TagSize + plain.Length];
        Span<byte> nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, output.AsSpan(NonceSize + TagSize), output.AsSpan(NonceSize, TagSize));
        return Prefix + Convert.ToBase64String(output);
    }

    public static string Decrypt(string stored)
    {
        // Rows that were written before encryption existed are returned as they are.
        if (!IsEncrypted(stored))
        {
            return stored;
        }

        byte[] input = Convert.FromBase64String(stored[Prefix.Length..]);
        byte[] plain = new byte[input.Length - NonceSize - TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(
            input.AsSpan(0, NonceSize),
            input.AsSpan(NonceSize + TagSize),
            input.AsSpan(NonceSize, TagSize),
            plain);
        return Encoding.UTF8.GetString(plain);
    }
}
