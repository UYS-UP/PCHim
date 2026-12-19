using Him.Persistence.Entities;

namespace Him.Application.Identity
{
    public sealed class AuthResult
    {
        private AuthResult(bool isSuccess, string errorMessage, UserEntity? user)
        {
            IsSuccess = isSuccess;
            ErrorMessage = errorMessage;
            User = user;
        }

        public bool IsSuccess { get; }

        public string ErrorMessage { get; }

        public UserEntity? User { get; }

        public static AuthResult Success(UserEntity user)
        {
            return new AuthResult(true, string.Empty, user);
        }

        public static AuthResult Failure(string errorMessage)
        {
            return new AuthResult(false, errorMessage, null);
        }
    }
}
