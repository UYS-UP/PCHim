using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Application.Identity;
using Him.Application.Monitoring;
using Him.Desktop.Events;
using Him.Desktop.Regions;
using Him.Persistence.Entities;
using Prism.Events;
using Prism.Regions;

namespace Him.Desktop.ViewModels
{
    public sealed partial class ShellViewModel : ObservableObject
    {
        private readonly IRegionManager _regionManager;
        private readonly IAuthService _authService;
        private readonly IEventAggregator _eventAggregator;
        private readonly MonitoringViewModel _monitoringViewModel;
        private bool _initialized;

        public ShellViewModel(
            IRegionManager regionManager,
            IAuthService authService,
            IEventAggregator eventAggregator,
            MonitoringViewModel monitoringViewModel)
        {
            _regionManager = regionManager;
            _authService = authService;
            _eventAggregator = eventAggregator;
            _monitoringViewModel = monitoringViewModel;
            _eventAggregator.GetEvent<UserLoggedInEvent>().Subscribe(OnUserLoggedIn);
        }

        [ObservableProperty]
        private bool isLoggedIn;

        [ObservableProperty]
        private string currentUserText = string.Empty;

        public void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.LoginView));
        }

        private void OnUserLoggedIn(UserEntity user)
        {
            IsLoggedIn = true;
            CurrentUserText = $"当前用户：{user.Username}";
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.PermissionView));
        }

        [RelayCommand]
        private void NavigateMonitoring()
        {
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.MonitoringView));
        }

        [RelayCommand]
        private void NavigatePermission()
        {
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.PermissionView));
        }

        [RelayCommand]
        private void NavigateConfiguration()
        {
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.ConfigurationView));
        }

        [RelayCommand]
        private async Task LogoutAsync()
        {
            try
            {
                await _monitoringViewModel.ShutdownAsync();
            }
            catch
            {
            }

            await _authService.LogoutAsync();
            IsLoggedIn = false;
            CurrentUserText = string.Empty;
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.LoginView));
        }
    }
}
