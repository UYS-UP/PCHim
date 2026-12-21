using System;
using System.Windows;
using Him.Application.Monitoring;
using Him.Desktop.Controls;

namespace Him.Desktop.Views
{
    public partial class PointHistoryWindow : Window
    {
        private PointHistoryViewModel? _viewModel;
        private bool _queryStarted;

        public PointHistoryWindow()
        {
            InitializeComponent();
            HistoryPlot.Plot.Axes.DateTimeTicksBottom();
            HistoryPlot.Plot.Legend.IsVisible = false;
            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            AttachViewModel(DataContext as PointHistoryViewModel);
            if (_viewModel != null && !_queryStarted)
            {
                _queryStarted = true;
                await _viewModel.QueryCommand.ExecuteAsync(null);
            }
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.PlotDataChanged -= OnPlotDataChanged;
                _viewModel = null;
            }
        }

        private void AttachViewModel(PointHistoryViewModel? viewModel)
        {
            if (ReferenceEquals(_viewModel, viewModel))
            {
                return;
            }

            if (_viewModel != null)
            {
                _viewModel.PlotDataChanged -= OnPlotDataChanged;
            }

            _viewModel = viewModel;
            if (_viewModel != null)
            {
                _viewModel.PlotDataChanged += OnPlotDataChanged;
            }

            RenderPlot();
        }

        private void OnPlotDataChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(RenderPlot));
                return;
            }

            RenderPlot();
        }

        private void RenderPlot()
        {
            var plot = HistoryPlot.Plot;
            plot.Clear();
            plot.Legend.IsVisible = false;
            if (_viewModel != null)
            {
                _viewModel.GetPlotData(out var timestampsMs, out var values);
                if (timestampsMs.Length > 0 && values.Length == timestampsMs.Length)
                {
                    var xs = new double[timestampsMs.Length];
                    for (var i = 0; i < timestampsMs.Length; i++)
                    {
                        xs[i] = DateTimeOffset.FromUnixTimeMilliseconds(timestampsMs[i]).LocalDateTime.ToOADate();
                    }

                    var scatter = plot.Add.Scatter(xs, values);
                    scatter.Color = TrendPlotPalette.GetColor(0);
                    scatter.LineWidth = 1.6f;
                    scatter.MarkerSize = 0;
                }
            }

            plot.Axes.AutoScale();
            HistoryPlot.Refresh();
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
