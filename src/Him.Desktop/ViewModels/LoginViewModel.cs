using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Application.Identity;
using Him.Desktop.Events;
using Prism.Events;
using Prism.Regions;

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
