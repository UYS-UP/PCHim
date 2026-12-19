using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Application.Identity;
using Him.Application.Permissions;
using Him.Desktop.Services;
using Him.Persistence.Entities;
using Prism.Regions;

namespace Him.Desktop.ViewModels
{
    public sealed partial class PermissionViewModel : ObservableObject, INavigationAware
    {
        private readonly IPermissionService _permissionService;
        private readonly IUserManagementService _managementService;
        private readonly IUserSession _session;
        private readonly IDialogPromptService _dialogService;

        public PermissionViewModel(
            IPermissionService permissionService,
            IUserManagementService managementService,
            IUserSession session,
            IDialogPromptService dialogService)
        {
            _permissionService = permissionService;
            _managementService = managementService;
            _session = session;
            _dialogService = dialogService;
        }

        public ObservableCollection<UserItemViewModel> Users { get; } = new ObservableCollection<UserItemViewModel>();

        public ObservableCollection<PermissionOptionViewModel> Permissions { get; } = new ObservableCollection<PermissionOptionViewModel>();

        [ObservableProperty]
        private bool hasPermission;

        [ObservableProperty]
        private bool isCreating;

        [ObservableProperty]
        private bool isProtectedAdmin;

        [ObservableProperty]
        private bool isPermissionEditingEnabled = true;

        [ObservableProperty]
        private UserItemViewModel? selectedUser;

        [ObservableProperty]
        private string editUsername = string.Empty;

        [ObservableProperty]
        private string editPassword = string.Empty;

        [ObservableProperty]
        private string editorTitle = "用户详情";

        [ObservableProperty]
        private string editorInfo = string.Empty;

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private string statusMessage = string.Empty;

        [ObservableProperty]
        private bool canDeleteUser;

        partial void OnSelectedUserChanged(UserItemViewModel? value)
        {
            if (value == null || IsCreating)
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            EditUsername = value.Username;
            EditPassword = string.Empty;
            IsProtectedAdmin = string.Equals(value.Username, IdentitySeed.ADMIN_USERNAME, System.StringComparison.OrdinalIgnoreCase);
            IsPermissionEditingEnabled = !IsProtectedAdmin;
            CanDeleteUser = !IsProtectedAdmin && !(_session.CurrentUser != null && _session.CurrentUser.Id == value.Id);
            EditorTitle = IsProtectedAdmin ? "编辑管理员（权限固定为全部）" : "编辑用户";
            EditorInfo = $"状态：{value.StatusText}    最近登录：{value.LastLoginText}";
            ApplyPermissionSelection(value.Details.PermissionIds);
        }

        [RelayCommand]
        private async Task LoadAsync()
        {
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            HasPermission = _permissionService.HasPermission(PermissionCodes.UsersManage);
            if (!HasPermission)
            {
                Users.Clear();
                Permissions.Clear();
                SelectedUser = null;
                EditorTitle = "权限控制";
                EditorInfo = "当前账号没有权限控制权限。";
                IsCreating = false;
                CanDeleteUser = false;
                return;
            }

            var selectedId = SelectedUser?.Id;
            var permissions = await _managementService.GetPermissionsAsync();
            Permissions.Clear();
            foreach (var permission in permissions)
            {
                Permissions.Add(new PermissionOptionViewModel(permission));
            }

            var users = await _managementService.GetUsersAsync();
            Users.Clear();
            foreach (var user in users)
            {
                Users.Add(new UserItemViewModel(user));
            }

            UserItemViewModel? target = null;
            if (selectedId.HasValue)
            {
                target = Users.FirstOrDefault(u => u.Id == selectedId.Value);
            }

            target ??= Users.FirstOrDefault();
            IsCreating = false;
            SelectedUser = target;
            if (target == null)
            {
                StartNewUser();
            }
        }

        [RelayCommand]
        private void NewUser()
        {
            if (!HasPermission)
            {
                return;
            }

            IsCreating = true;
            SelectedUser = null;
            StartNewUser();
        }

        private void StartNewUser()
        {
            IsCreating = true;
            EditUsername = string.Empty;
            EditPassword = string.Empty;
            IsProtectedAdmin = false;
            IsPermissionEditingEnabled = true;
            CanDeleteUser = false;
            EditorTitle = "添加用户";
            EditorInfo = "请填写登录名称、初始密码并勾选权限。";
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            foreach (var permission in Permissions)
            {
                permission.IsChecked = false;
            }
        }

        [RelayCommand]
        private async Task SaveAsync()
        {
            if (!HasPermission)
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            var permissionIds = Permissions.Where(p => p.IsChecked).Select(p => p.Id).ToList();
            OperationResult result;
            if (IsCreating)
            {
                result = await _managementService.CreateUserAsync(EditUsername, EditPassword, permissionIds);
                if (result.IsSuccess)
                {
                    var createdName = EditUsername.Trim();
                    await ReloadAsync(null);
                    var created = Users.FirstOrDefault(u => string.Equals(u.Username, createdName, System.StringComparison.OrdinalIgnoreCase));
                    if (created != null)
                    {
                        IsCreating = false;
                        SelectedUser = created;
                    }

                    StatusMessage = "用户已添加。";
                }
            }
            else if (SelectedUser != null)
            {
                var selectedId = SelectedUser.Id;
                result = await _managementService.UpdateUserAsync(
                    selectedId,
                    EditUsername,
                    string.IsNullOrEmpty(EditPassword) ? null : EditPassword,
                    permissionIds);
                if (result.IsSuccess)
                {
                    await ReloadAsync(selectedId);
                    StatusMessage = "用户已更新。";
                }
            }
            else
            {
                result = OperationResult.Fail("请先选择或新建用户。");
            }

            if (!result.IsSuccess)
            {
                ErrorMessage = result.ErrorMessage;
            }
            else
            {
                EditPassword = string.Empty;
            }
        }

        [RelayCommand]
        private async Task DeleteAsync()
        {
            if (!HasPermission || SelectedUser == null || IsCreating || !CanDeleteUser)
            {
                return;
            }

            var target = SelectedUser;
            if (!_dialogService.Confirm("删除用户", $"确定删除用户“{target.Username}”吗？"))
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            var result = await _managementService.DeleteUserAsync(target.Id);
            if (!result.IsSuccess)
            {
                ErrorMessage = result.ErrorMessage;
                return;
            }

            await ReloadAsync(null);
            StatusMessage = "用户已删除。";
        }

        private async Task ReloadAsync(long? selectId)
        {
            var users = await _managementService.GetUsersAsync();
            Users.Clear();
            foreach (var user in users)
            {
                Users.Add(new UserItemViewModel(user));
            }

            var target = selectId.HasValue ? Users.FirstOrDefault(u => u.Id == selectId.Value) : Users.FirstOrDefault();
            target ??= Users.FirstOrDefault();
            IsCreating = false;
            SelectedUser = target;
            if (target == null)
            {
                StartNewUser();
            }
        }

        private void ApplyPermissionSelection(IReadOnlyList<int> permissionIds)
        {
            foreach (var permission in Permissions)
            {
                permission.IsChecked = permissionIds.Contains(permission.Id);
            }

            if (IsProtectedAdmin)
            {
                foreach (var permission in Permissions)
                {
                    permission.IsChecked = true;
                }
            }
        }

        public void OnNavigatedTo(NavigationContext navigationContext)
        {
            _ = LoadAsync();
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
