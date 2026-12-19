using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Him.Application.Monitoring;

namespace Him.Desktop.Views
{
    public partial class MonitoringView : UserControl
    {
        private readonly DispatcherTimer _refreshTimer;

        public MonitoringView()
        {
            InitializeComponent();
            _refreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _refreshTimer.Tick += OnRefreshTick;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is MonitoringViewModel viewModel)
            {
                viewModel.Initialize();
                viewModel.Refresh();
            }

            _refreshTimer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _refreshTimer.Stop();
        }

        private void OnRefreshTick(object? sender, EventArgs e)
        {
            if (DataContext is MonitoringViewModel viewModel)
            {
                viewModel.Refresh();
            }
        }
    }
}
