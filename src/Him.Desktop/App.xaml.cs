using System;
using System.Windows;
using Him.Application.Configuration;
using Him.Application.Identity;
using Him.Application.Monitoring;
using Him.Application.Permissions;
using Him.Application.Security;
using Him.Desktop.Services;
using Him.Desktop.ViewModels;
using Him.Desktop.Views;
using Him.Persistence.InMemory;
using Him.Persistence.Repositories;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Mvvm;

namespace Him.Desktop
{
    public partial class App : PrismApplication
    {
        protected override Window CreateShell()
        {
            return Container.Resolve<ShellWindow>();
        }

        protected override void RegisterTypes(IContainerRegistry containerRegistry)
        {
            var hasher = new Pbkdf2PasswordHasher();
            var timeProvider = TimeProvider.System;
            var store = IdentitySeed.CreateDefaultStore(hasher, timeProvider);
            var session = new UserSession();

            containerRegistry.RegisterInstance<IPasswordHasher>(hasher);
            containerRegistry.RegisterInstance<TimeProvider>(timeProvider);
            containerRegistry.RegisterInstance<InMemoryIdentityStore>(store);
            containerRegistry.RegisterInstance<UserSession>(session);
            containerRegistry.RegisterInstance<IUserSession>(session);
            containerRegistry.RegisterSingleton<IUserRepository, InMemoryUserRepository>();
            containerRegistry.RegisterSingleton<IPermissionRepository, InMemoryPermissionRepository>();
            containerRegistry.RegisterSingleton<IAuthService, AuthService>();
            containerRegistry.RegisterSingleton<IUserManagementService, UserManagementService>();
            containerRegistry.RegisterSingleton<IPermissionService, PermissionService>();
            containerRegistry.RegisterSingleton<IDialogPromptService, DialogPromptService>();
            containerRegistry.RegisterSingleton<IConfigFileService, ConfigFileService>();
            containerRegistry.RegisterSingleton<IConfigPromptService, ConfigPromptService>();
            containerRegistry.RegisterSingleton<IAlarmHistoryDialogService, AlarmHistoryDialogService>();
            containerRegistry.RegisterSingleton<ConfigurationWorkspace>();
            containerRegistry.RegisterSingleton<MonitoringViewModel>();

            ViewModelLocationProvider.Register<LoginView, LoginViewModel>();
            ViewModelLocationProvider.Register<PermissionView, PermissionViewModel>();
            ViewModelLocationProvider.Register<ConfigurationView, ConfigurationViewModel>();
            ViewModelLocationProvider.Register<MonitoringView>(() => Container.Resolve<MonitoringViewModel>());
            ViewModelLocationProvider.Register<ShellWindow, ShellViewModel>();

            containerRegistry.RegisterForNavigation<LoginView>();
            containerRegistry.RegisterForNavigation<PermissionView>();
            containerRegistry.RegisterForNavigation<ConfigurationView>();
            containerRegistry.RegisterForNavigation<MonitoringView>();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                Container.Resolve<MonitoringViewModel>().ShutdownAsync().GetAwaiter().GetResult();
            }
            catch
            {
            }

            try
            {
                Container.Resolve<IAuthService>().LogoutAsync().GetAwaiter().GetResult();
            }
            catch
            {
            }

            base.OnExit(e);
        }
    }
}
