using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Him.Application.Monitoring;
using ScottPlot;

namespace Him.Desktop.Controls
{
    public partial class TrendPlotControl : UserControl
    {
        public static readonly DependencyProperty TabProperty = DependencyProperty.Register(
            nameof(Tab),
            typeof(ConnectionMonitorTabViewModel),
            typeof(TrendPlotControl),
            new PropertyMetadata(null, OnDependencyChanged));

        public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
            nameof(Mode),
            typeof(TrendPlotMode),
            typeof(TrendPlotControl),
            new PropertyMetadata(TrendPlotMode.Overview, OnDependencyChanged));

        private readonly DispatcherTimer _timer;
        private long _lastSignature = long.MinValue;
        private bool _loaded;

        public TrendPlotControl()
        {
            InitializeComponent();
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _timer.Tick += (_, _) => RenderIfChanged();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            SetupPlot();
        }

        public ConnectionMonitorTabViewModel? Tab
        {
            get => (ConnectionMonitorTabViewModel?)GetValue(TabProperty);
            set => SetValue(TabProperty, value);
        }

        public TrendPlotMode Mode
        {
            get => (TrendPlotMode)GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }

        private static void OnDependencyChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
        {
            var control = (TrendPlotControl)dependencyObject;
            control._lastSignature = long.MinValue;
            control.RenderIfChanged();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _loaded = true;
            _lastSignature = long.MinValue;
            RenderIfChanged();
            _timer.Start();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            _loaded = false;
        }

        private void SetupPlot()
        {
            var plot = PlotView.Plot;
            plot.Axes.DateTimeTicksBottom();
            plot.Legend.FontName = "Microsoft YaHei UI";
            plot.Legend.FontSize = 11;
            plot.Legend.IsVisible = false;
            PlotView.Refresh();
        }

        private void RenderIfChanged()
        {
            if (!_loaded)
            {
                return;
            }

            var series = new List<(TrendSnapshot Snapshot, string Label, int ColorIndex)>();
            var signature = -1L;
            var tab = Tab;
            if (tab != null)
            {
                if (Mode == TrendPlotMode.SelectedPoint)
                {
                    var point = tab.SelectedPoint;
                    if (point != null)
                    {
                        var snapshot = point.GetTrendSnapshot();
                        series.Add((snapshot, $"{point.DeviceId}.{point.PointId}", point.TrendColorIndex));
                        signature = Mix(Mix(17L, point.TrendColorIndex), snapshot.Version);
                    }
                }
                else
                {
                    signature = 23L;
                    foreach (var device in tab.Devices)
                    {
                        foreach (var point in device.Points)
                        {
                            if (!point.IsTrendChecked)
                            {
                                continue;
                            }

                            var snapshot = point.GetTrendSnapshot();
                            series.Add((snapshot, $"{point.DeviceId}.{point.PointId}", point.TrendColorIndex));
                            signature = Mix(Mix(signature, point.TrendColorIndex), snapshot.Version);
                        }
                    }
                }
            }

            if (signature == _lastSignature)
            {
                return;
            }

            _lastSignature = signature;
            var plot = PlotView.Plot;
            plot.Clear();
            var drawn = 0;
            foreach (var item in series)
            {
                var count = item.Snapshot.Timestamps.Length;
                if (count == 0)
                {
                    continue;
                }

                var xs = new double[count];
                for (var i = 0; i < count; i++)
                {
                    xs[i] = item.Snapshot.Timestamps[i].ToLocalTime().ToOADate();
                }

                var scatter = plot.Add.Scatter(xs, item.Snapshot.Values);
                scatter.Color = TrendPlotPalette.GetColor(item.ColorIndex);
                scatter.LineWidth = 1.6f;
                scatter.MarkerSize = 0;
                scatter.LegendText = item.Label;
                drawn++;
            }

            plot.Legend.IsVisible = Mode == TrendPlotMode.Overview && drawn > 0;
            if (plot.Legend.IsVisible)
            {
                plot.ShowLegend(Alignment.UpperRight);
            }

            plot.Axes.AutoScale();
            PlotView.Refresh();
        }

        private static long Mix(long hash, long value)
        {
            unchecked
            {
                return (hash * 1099511628211L) ^ value;
            }
        }
    }
}
