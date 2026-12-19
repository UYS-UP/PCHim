using System.Windows;
using Him.Application.Monitoring;
using Him.Desktop.Views;

namespace Him.Desktop.Services
{
    public sealed class AlarmHistoryDialogService : IAlarmHistoryDialogService
    {
        public void Show(AlarmHistoryViewModel viewModel)
        {
            var window = new AlarmHistoryWindow
            {
                DataContext = viewModel
            };
            if (System.Windows.Application.Current?.MainWindow != null)
            {
                window.Owner = System.Windows.Application.Current.MainWindow;
            }

            try
            {
                window.ShowDialog();
            }
            finally
            {
                viewModel.Dispose();
            }
        }
    }
}
