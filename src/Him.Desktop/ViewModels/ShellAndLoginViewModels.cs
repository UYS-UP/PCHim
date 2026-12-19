using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Application.Identity;
using Him.Persistence.Entities;
using Prism.Events;
using Prism.Regions;
using Him.Desktop.Events;
using Him.Desktop.Regions;

namespace Him.Desktop.ViewModels
{
    public sealed partial class ShellViewModel : ObservableObject
    {
        private readonly IRegionManager _regionManager;
        private readonly IAuthService _authService;
        private readonly IEventAggregator _eventAggregator;
        private bool _initialized;

        public ShellViewModel(
            IRegionManager regionManager,
            IAuthService authService,
            IEventAggregator eventAggregator)
        {
            _regionManager = regionManager;
            _authService = authService;
            _eventAggregator = eventAggregator;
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
        private void NavigatePermission()
        {
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.PermissionView));
        }

        [RelayCommand]
        private async Task LogoutAsync()
        {
            await _authService.LogoutAsync();
            IsLoggedIn = false;
            CurrentUserText = string.Empty;
            _regionManager.RequestNavigate(RegionNames.ContentRegion, nameof(Views.LoginView));
        }
    }
}

namespace Him.Desktop.ViewModels
{
    public sealed partial class LoginViewModel : ObservableObject, INavigationAware
    {
        private readonly IAuthService _authService;
        private readonly IEventAggregator _eventAggregator;

        public LoginViewModel(IAuthService authService, IEventAggregator eventAggregator)
        {
            _authService = authService;
            _eventAggregator = eventAggregator;
        }

        [ObservableProperty]
        private string username = string.Empty;

        [ObservableProperty]
        private string password = string.Empty;

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private bool isBusy;

        [RelayCommand]
        private async Task LoginAsync()
        {
            if (IsBusy)
            {
                return;
            }

            ErrorMessage = string.Empty;
            IsBusy = true;
            try
            {
                var result = await _authService.LoginAsync(Username, Password);
                if (!result.IsSuccess)
                {
                    ErrorMessage = result.ErrorMessage;
                    return;
                }

                Password = string.Empty;
                _eventAggregator.GetEvent<UserLoggedInEvent>().Publish(result.User!);
            }
            finally
            {
                IsBusy = false;
            }
        }

        public void OnNavigatedTo(NavigationContext navigationContext)
        {
            ErrorMessage = string.Empty;
            Password = string.Empty;
        }

        public bool IsNavigationTarget(NavigationContext navigationContext)
        {
            return true;
        }

        public void OnNavigatedFrom(NavigationContext navigationContext)
        {
        }
    }
}

namespace Him.Desktop.ViewModels
{
    public sealed partial class PermissionOptionViewModel : ObservableObject
    {
        public PermissionOptionViewModel(PermissionEntity permission)
        {
            Permission = permission;
        }

        public PermissionEntity Permission { get; }

        public int Id => Permission.Id;

        public string Name => Permission.Name;

        public string Module => Permission.Module;

        public string Description => Permission.Description;

        [ObservableProperty]
        private bool isChecked;
    }

    public sealed partial class UserItemViewModel : ObservableObject
    {
        public UserItemViewModel(UserDetails details)
        {
            Details = details;
        }

        public UserDetails Details { get; }

        public long Id => Details.User.Id;

        public string Username => Details.User.Username;

        public string StatusText => Details.User.Status == UserStatus.Online ? "在线" : "离线";

        public string LastLoginText => Details.User.LastLoginAtUtc.HasValue
            ? Details.User.LastLoginAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : "-";
    }
}
