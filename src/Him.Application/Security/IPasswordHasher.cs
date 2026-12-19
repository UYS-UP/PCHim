namespace Him.Application.Security
{
    public interface IPasswordHasher
    {
        string HashPassword(string password);

        bool VerifyPassword(string password, string encodedHash);
    }
}
