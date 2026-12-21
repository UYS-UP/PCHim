using System.Windows;
using Him.Application.Monitoring;
using Him.Desktop.Views;

namespace Him.Desktop.Services
{
    public sealed class PointHistoryDialogService : IPointHistoryDialogService
    {
        public void Show(PointHistoryViewModel viewModel)
        {
            var window = new PointHistoryWindow
            {
                DataContext = viewModel
            };
            if (System.Windows.Application.Current?.MainWindow != null)
            {
                window.Owner = System.Windows.Application.Current.MainWindow;
            }

            window.ShowDialog();
        }
    }
}
