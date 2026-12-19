using Him.Application.Identity;
using Him.Application.Permissions;
using Him.Application.Security;
using Him.Persistence.Entities;
using Him.Persistence.InMemory;
using NUnit.Framework;

namespace Him.Tests.Identity;

[TestFixture]
public class IdentityTests
{
    [Test]
    public async Task Admin_Login_Updates_Status_And_LastLogin_And_Logout_Sets_Offline()
    {
        var env = CreateEnvironment();
        var time = env.Time;
        var loginMoment = time.GetUtcNow().UtcDateTime;

        var login = await env.Auth.LoginAsync("admin", "123456");

        Assert.That(login.IsSuccess, Is.True, login.ErrorMessage);
        Assert.That(login.User!.Username, Is.EqualTo("admin"));
        Assert.That(env.Session.IsAuthenticated, Is.True);
        Assert.That(env.Permissions.HasPermission(PermissionCodes.UsersManage), Is.True);
        var stored = await env.Users.GetByIdAsync(1);
        Assert.That(stored!.Status, Is.EqualTo(UserStatus.Online));
        Assert.That(stored.LastLoginAtUtc, Is.EqualTo(loginMoment));

        await env.Auth.LogoutAsync();

        Assert.That(env.Session.IsAuthenticated, Is.False);
        stored = await env.Users.GetByIdAsync(1);
        Assert.That(stored!.Status, Is.EqualTo(UserStatus.Offline));
        Assert.That(stored.LastLoginAtUtc, Is.EqualTo(loginMoment));
    }

    [Test]
    public async Task Invalid_Credentials_Fail_Without_Session()
    {
        var env = CreateEnvironment();

        var wrong = await env.Auth.LoginAsync("admin", "bad-password");
        var unknown = await env.Auth.LoginAsync("nobody", "123456");
        var empty = await env.Auth.LoginAsync("", "");

        Assert.That(wrong.IsSuccess, Is.False);
        Assert.That(unknown.IsSuccess, Is.False);
        Assert.That(empty.IsSuccess, Is.False);
        Assert.That(env.Session.IsAuthenticated, Is.False);
    }

    [Test]
    public void PasswordHasher_Uses_Random_Salt_And_Fixed_Format()
    {
        var hasher = new Pbkdf2PasswordHasher();
        var first = hasher.HashPassword("123456");
        var second = hasher.HashPassword("123456");

        Assert.That(first, Is.Not.EqualTo(second));
        Assert.That(first, Does.Not.Contain("123456"));
        Assert.That(first, Does.StartWith("PBKDF2-SHA256$100000$"));
        Assert.That(hasher.VerifyPassword("123456", first), Is.True);
        Assert.That(hasher.VerifyPassword("123456", second), Is.True);
        Assert.That(hasher.VerifyPassword("wrong", first), Is.False);
        Assert.That(hasher.VerifyPassword("123456", "invalid"), Is.False);
    }

    [Test]
    public async Task Admin_Can_Create_Update_Delete_And_Assign_User_Permissions()
    {
        var env = CreateEnvironment();
        await env.Auth.LoginAsync("admin", "123456");
        var permissions = await env.Management.GetPermissionsAsync();
        var devicesView = permissions.Single(p => p.Code == PermissionCodes.DevicesView).Id;
        var alarmsAck = permissions.Single(p => p.Code == PermissionCodes.AlarmsAck).Id;

        var create = await env.Management.CreateUserAsync("operator", "123456", new[] { devicesView });
        Assert.That(create.IsSuccess, Is.True, create.ErrorMessage);

        var details = (await env.Management.GetUsersAsync()).Single(u => u.User.Username == "operator");
        Assert.That(details.PermissionIds, Is.EquivalentTo(new[] { devicesView }));

        var duplicate = await env.Management.CreateUserAsync("operator", "123456", Array.Empty<int>());
        Assert.That(duplicate.IsSuccess, Is.False);

        await env.Auth.LogoutAsync();
        var operatorLogin = await env.Auth.LoginAsync("operator", "123456");
        Assert.That(operatorLogin.IsSuccess, Is.True);
        Assert.That(env.Permissions.HasPermission(PermissionCodes.DevicesView), Is.True);
        Assert.That(env.Permissions.HasPermission(PermissionCodes.UsersManage), Is.False);
        var denied = await env.Management.CreateUserAsync("other", "123456", Array.Empty<int>());
        Assert.That(denied.IsSuccess, Is.False);
        Assert.That(denied.ErrorMessage, Does.Contain("权限不足"));

        await env.Auth.LogoutAsync();
        await env.Auth.LoginAsync("admin", "123456");
        var update = await env.Management.UpdateUserAsync(details.User.Id, "operator2", "654321", new[] { alarmsAck });
        Assert.That(update.IsSuccess, Is.True, update.ErrorMessage);

        Assert.That((await env.Auth.LoginAsync("operator", "123456")).IsSuccess, Is.False);
        await env.Auth.LogoutAsync();
        var renamedLogin = await env.Auth.LoginAsync("operator2", "654321");
        Assert.That(renamedLogin.IsSuccess, Is.True, renamedLogin.ErrorMessage);
        Assert.That(env.Permissions.HasPermission(PermissionCodes.AlarmsAck), Is.True);
        Assert.That(env.Permissions.HasPermission(PermissionCodes.DevicesView), Is.False);

        await env.Auth.LogoutAsync();
        await env.Auth.LoginAsync("admin", "123456");
        var delete = await env.Management.DeleteUserAsync(details.User.Id);
        Assert.That(delete.IsSuccess, Is.True, delete.ErrorMessage);
        Assert.That((await env.Management.GetUsersAsync()).Any(u => u.User.Id == details.User.Id), Is.False);
    }

    [Test]
    public async Task BuiltIn_Admin_Cannot_Be_Deleted_Renamed_Or_Lose_Permissions()
    {
        var env = CreateEnvironment();
        await env.Auth.LoginAsync("admin", "123456");

        Assert.That((await env.Management.DeleteUserAsync(1)).IsSuccess, Is.False);
        Assert.That((await env.Management.UpdateUserAsync(1, "root", null, Array.Empty<int>())).IsSuccess, Is.False);

        var update = await env.Management.UpdateUserAsync(1, "admin", null, Array.Empty<int>());
        Assert.That(update.IsSuccess, Is.True, update.ErrorMessage);
        Assert.That(env.Permissions.HasPermission(PermissionCodes.UsersManage), Is.True);
        var details = (await env.Management.GetUsersAsync()).Single(u => u.User.Id == 1);
        Assert.That(details.PermissionIds.Count, Is.EqualTo((await env.Management.GetPermissionsAsync()).Count));
    }

    private static TestEnvironment CreateEnvironment()
    {
        var time = new TestTimeProvider();
        var hasher = new Pbkdf2PasswordHasher();
        var store = IdentitySeed.CreateDefaultStore(hasher, time);
        var users = new InMemoryUserRepository(store);
        var permissionsRepo = new InMemoryPermissionRepository(store);
        var session = new UserSession();
        var auth = new AuthService(users, permissionsRepo, hasher, session, time);
        var management = new UserManagementService(users, permissionsRepo, hasher, session, time);
        var permissions = new PermissionService(session);
        return new TestEnvironment(time, users, session, auth, management, permissions);
    }

    private sealed record TestEnvironment(
        TestTimeProvider Time,
        InMemoryUserRepository Users,
        UserSession Session,
        IAuthService Auth,
        IUserManagementService Management,
        IPermissionService Permissions);
}
