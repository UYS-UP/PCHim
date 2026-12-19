using System.Windows;
using System.Windows.Controls;
using Him.Application.Configuration;

namespace Him.Desktop.Views
{
    public partial class ConfigurationView : UserControl
    {
        public ConfigurationView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is ConfigurationViewModel viewModel)
            {
                viewModel.Initialize();
            }
        }
    }
}
