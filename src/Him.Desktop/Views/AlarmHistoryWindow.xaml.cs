using System.Windows;

namespace Him.Desktop.Views
{
    public partial class AlarmHistoryWindow : Window
    {
        public AlarmHistoryWindow()
        {
            InitializeComponent();
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
