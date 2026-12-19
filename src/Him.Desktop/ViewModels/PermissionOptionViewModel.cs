using CommunityToolkit.Mvvm.ComponentModel;
using Him.Persistence.Entities;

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
}
