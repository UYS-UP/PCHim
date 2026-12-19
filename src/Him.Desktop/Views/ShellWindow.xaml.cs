using System.Windows;
using Him.Desktop.ViewModels;

namespace Him.Desktop.Views
{
    public partial class ShellWindow : Window
    {
        public ShellWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is ShellViewModel viewModel)
            {
                viewModel.Initialize();
            }
        }
    }
}
