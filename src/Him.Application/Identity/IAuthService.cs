using System.Threading;
using System.Threading.Tasks;

namespace Him.Application.Identity
{
    public interface IAuthService
    {
        Task<AuthResult> LoginAsync(string username, string password, CancellationToken cancellationToken = default);

        Task LogoutAsync(CancellationToken cancellationToken = default);
    }
}
