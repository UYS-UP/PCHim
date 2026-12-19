using System;
using System.Security.Cryptography;

namespace Him.Application.Security
{
    public interface IPasswordHasher
    {
        string HashPassword(string password);

        bool VerifyPassword(string password, string encodedHash);
    }

    public sealed class Pbkdf2PasswordHasher : IPasswordHasher
    {
        private const string ALGORITHM = "PBKDF2-SHA256";
        private const int ITERATIONS = 100000;
        private const int SALT_SIZE = 16;
        private const int HASH_SIZE = 32;

        public string HashPassword(string password)
        {
            if (password == null)
            {
                throw new ArgumentNullException(nameof(password));
            }

            var salt = new byte[SALT_SIZE];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(salt);
            }

            var hash = Derive(password, salt, ITERATIONS, HASH_SIZE);
            return $"{ALGORITHM}${ITERATIONS}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
        }

        public bool VerifyPassword(string password, string encodedHash)
        {
            if (password == null || string.IsNullOrWhiteSpace(encodedHash))
            {
                return false;
            }

            try
            {
                var parts = encodedHash.Split('$');
                if (parts.Length != 4 || !string.Equals(parts[0], ALGORITHM, StringComparison.Ordinal))
                {
                    return false;
                }

                if (!int.TryParse(parts[1], out var iterations) || iterations <= 0)
                {
                    return false;
                }

                var salt = Convert.FromBase64String(parts[2]);
                var expected = Convert.FromBase64String(parts[3]);
                var actual = Derive(password, salt, iterations, expected.Length);
                return FixedTimeEquals(expected, actual);
            }
            catch (Exception ex) when (ex is FormatException || ex is CryptographicException || ex is ArgumentException)
            {
                return false;
            }
        }

        private static byte[] Derive(string password, byte[] salt, int iterations, int length)
        {
            using (var deriveBytes = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
            {
                return deriveBytes.GetBytes(length);
            }
        }

        private static bool FixedTimeEquals(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            var difference = 0;
            for (var i = 0; i < left.Length; i++)
            {
                difference |= left[i] ^ right[i];
            }

            return difference == 0;
        }
    }
}
