using System.Security.Cryptography;

namespace NexusFpt.Services;

/// <summary>
/// Secure password hashing and verification helper using PBKDF2-HMAC-SHA256.
/// </summary>
public static class PasswordSecurity
{
    private const string Prefix = "PBKDF2";
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;

    public static string HashPassword(string plainPassword)
    {
        if (string.IsNullOrEmpty(plainPassword))
        {
            throw new ArgumentException("Password cannot be empty.", nameof(plainPassword));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            plainPassword,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool IsHashed(string? storedPassword)
    {
        return !string.IsNullOrEmpty(storedPassword)
            && storedPassword.StartsWith($"{Prefix}$", StringComparison.Ordinal);
    }

    public static bool VerifyPassword(string? storedPassword, string? providedPassword)
    {
        if (string.IsNullOrEmpty(storedPassword) || string.IsNullOrEmpty(providedPassword))
        {
            return false;
        }

        if (!IsHashed(storedPassword))
        {
            return string.Equals(storedPassword, providedPassword, StringComparison.Ordinal);
        }

        string[] parts = storedPassword.Split('$');
        if (parts.Length != 4 || !int.TryParse(parts[1], out int iterations) || iterations <= 0)
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expectedHash = Convert.FromBase64String(parts[3]);
            byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
                providedPassword,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expectedHash.Length);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
