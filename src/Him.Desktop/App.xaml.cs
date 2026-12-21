using System;
using System.Windows;
using Him.Application.Auditing;
using Him.Application.Configuration;
using Him.Application.Identity;
using Him.Application.Monitoring;
using Him.Application.Permissions;
using Him.Application.Security;
using Him.Desktop.Services;
using Him.Desktop.ViewModels;
using Him.Desktop.Views;
using Him.Persistence.Repositories;
using Him.Persistence.Sqlite;
using Prism.DryIoc;
using Prism.Ioc;
using Prism.Mvvm;

namespace Him.Desktop
{
    public partial class App : PrismApplication
    {
        protected override Window CreateShell()
        {
            try
            {
                Container.Resolve<DatabaseInitializer>().InitializeAsync().GetAwaiter().GetResult();
                Container.Resolve<SqliteIdentitySeed>().EnsureSeededAsync().GetAwaiter().GetResult();
                Container.Resolve<PersistenceCleanupService>().Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"数据库初始化失败：{ex.Message}",
                    "HIM 工业上位机",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                throw;
            }

            return Container.Resolve<ShellWindow>();
        }

        protected override void RegisterTypes(IContainerRegistry containerRegistry)
        {
            var hasher = new Pbkdf2PasswordHasher();
            var timeProvider = TimeProvider.System;
            var session = new UserSession();
            var databaseOptions = DatabaseSettingsLoader.Load();
            var connectionFactory = new SqliteConnectionFactory(databaseOptions);

            containerRegistry.RegisterInstance<IPasswordHasher>(hasher);
            containerRegistry.RegisterInstance<TimeProvider>(timeProvider);
            containerRegistry.RegisterInstance<UserSession>(session);
            containerRegistry.RegisterInstance<IUserSession>(session);
            containerRegistry.RegisterInstance(databaseOptions);
            containerRegistry.RegisterInstance(connectionFactory);

            containerRegistry.RegisterSingleton<DatabaseInitializer>();
            containerRegistry.RegisterSingleton<SqliteIdentitySeed>();
            containerRegistry.RegisterSingleton<IUserRepository, SqliteUserRepository>();
            containerRegistry.RegisterSingleton<IPermissionRepository, SqlitePermissionRepository>();
            containerRegistry.RegisterSingleton<IAlarmHistoryRepository, SqliteAlarmHistoryRepository>();
            containerRegistry.RegisterSingleton<IPointHistoryRepository, SqlitePointHistoryRepository>();
            containerRegistry.RegisterSingleton<IOperationLogRepository, SqliteOperationLogRepository>();
            containerRegistry.RegisterSingleton<IOperationLogService, OperationLogService>();
            containerRegistry.RegisterSingleton<IAlarmHistoryPersistenceService, AlarmHistoryPersistenceService>();
            containerRegistry.RegisterSingleton<IPointHistoryPersistenceService, PointHistoryPersistenceService>();
            containerRegistry.RegisterSingleton<IPointHistoryDialogService, PointHistoryDialogService>();
            containerRegistry.RegisterSingleton<PersistenceCleanupService>();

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
                Container.Resolve<PersistenceCleanupService>().DisposeAsync().AsTask().GetAwaiter().GetResult();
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

            try
            {
                if (Container.Resolve<IPointHistoryPersistenceService>() is IAsyncDisposable pointHistoryPersistence)
                {
                    pointHistoryPersistence.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            catch
            {
            }

            try
            {
                if (Container.Resolve<IAlarmHistoryPersistenceService>() is IAsyncDisposable alarmPersistence)
                {
                    alarmPersistence.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            catch
            {
            }

            try
            {
                if (Container.Resolve<IOperationLogService>() is IAsyncDisposable auditPersistence)
                {
                    auditPersistence.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            catch
            {
            }

            base.OnExit(e);
        }
    }
}
