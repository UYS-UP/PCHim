using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Core.Points;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Application.Monitoring
{
    public sealed partial class PointHistoryViewModel : ObservableObject
    {
        private const int RAW_LIMIT = 5000;
        private const int AGGREGATED_LIMIT = 2000;
        private static readonly long[] BUCKET_STEPS_MS =
        {
            1000,
            5000,
            10000,
            30000,
            60000,
            300000,
            900000,
            3600000,
            21600000
        };

        private readonly string _connectionId;
        private readonly MonitoringPointDefinition _definition;
        private readonly IPointHistoryRepository _repository;
        private readonly TimeProvider _timeProvider;
        private long[] _plotTimestampsMs = Array.Empty<long>();
        private double[] _plotValues = Array.Empty<double>();

        public PointHistoryViewModel(
            string connectionId,
            MonitoringPointDefinition definition,
            IPointHistoryRepository repository,
            TimeProvider? timeProvider = null)
        {
            _connectionId = connectionId ?? throw new ArgumentNullException(nameof(connectionId));
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _timeProvider = timeProvider ?? TimeProvider.System;
            RangeOptions = new[]
            {
                new PointHistoryRangeOption("最近 15 分钟", TimeSpan.FromMinutes(15)),
                new PointHistoryRangeOption("最近 1 小时", TimeSpan.FromHours(1)),
                new PointHistoryRangeOption("最近 8 小时", TimeSpan.FromHours(8)),
                new PointHistoryRangeOption("最近 24 小时", TimeSpan.FromHours(24)),
                new PointHistoryRangeOption("最近 7 天", TimeSpan.FromDays(7)),
                new PointHistoryRangeOption("最近 30 天", TimeSpan.FromDays(30)),
                new PointHistoryRangeOption("自定义", null)
            };
            selectedRange = RangeOptions[1];
            PointTitle = string.IsNullOrWhiteSpace(definition.Name)
                ? $"{definition.DeviceId}/{definition.PointId}"
                : $"{definition.DeviceId}/{definition.PointId} · {definition.Name}";
            PointInfoText = $"数据类型：{definition.DataTypeText}    单位：{(string.IsNullOrEmpty(definition.Unit) ? "--" : definition.Unit)}";
            UpdateQuickRangePreview(TimeSpan.FromHours(1));
        }

        public string PointTitle { get; }

        public string PointInfoText { get; }

        public bool IsNumeric =>
            _definition.DataType != PointValueKind.String &&
            _definition.DataType != PointValueKind.Bytes &&
            _definition.DataType != PointValueKind.None;

        public IReadOnlyList<PointHistoryRangeOption> RangeOptions { get; }

        public ObservableCollection<PointHistoryRowViewModel> Rows { get; } = new ObservableCollection<PointHistoryRowViewModel>();

        public ObservableCollection<PointHistoryBucketRowViewModel> Buckets { get; } = new ObservableCollection<PointHistoryBucketRowViewModel>();

        [ObservableProperty]
        private PointHistoryRangeOption selectedRange;

        [ObservableProperty]
        private bool isCustomRange;

        [ObservableProperty]
        private string startTimeText = string.Empty;

        [ObservableProperty]
        private string endTimeText = string.Empty;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private string statusMessage = string.Empty;

        [ObservableProperty]
        private bool isAggregated;

        public bool IsRawMode => !IsAggregated;

        [ObservableProperty]
        private bool hasPlotData;

        [ObservableProperty]
        private string plotMessage = string.Empty;

        [ObservableProperty]
        private string sampleCountText = "0";

        [ObservableProperty]
        private string latestValueText = "--";

        [ObservableProperty]
        private string minimumValueText = "--";

        [ObservableProperty]
        private string maximumValueText = "--";

        [ObservableProperty]
        private string averageValueText = "--";

        [ObservableProperty]
        private string badQualityCountText = "0";

        [ObservableProperty]
        private string modeText = string.Empty;

        public event Action? PlotDataChanged;

        public void GetPlotData(out long[] timestampsMs, out double[] values)
        {
            timestampsMs = (long[])_plotTimestampsMs.Clone();
            values = (double[])_plotValues.Clone();
        }

        partial void OnSelectedRangeChanged(PointHistoryRangeOption value)
        {
            if (value == null)
            {
                return;
            }

            if (value.Duration.HasValue)
            {
                IsCustomRange = false;
                UpdateQuickRangePreview(value.Duration.Value);
            }
            else
            {
                IsCustomRange = true;
                if (string.IsNullOrWhiteSpace(StartTimeText) || string.IsNullOrWhiteSpace(EndTimeText))
                {
                    UpdateQuickRangePreview(TimeSpan.FromHours(1));
                }
            }
        }

        partial void OnIsAggregatedChanged(bool value)
        {
            OnPropertyChanged(nameof(IsRawMode));
        }

        [RelayCommand]
        private async Task QueryAsync()
        {
            if (IsBusy)
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            DateTime startLocal;
            DateTime endLocal;
            if (SelectedRange != null && SelectedRange.Duration.HasValue)
            {
                var nowLocal = _timeProvider.GetUtcNow().ToLocalTime().DateTime;
                endLocal = nowLocal;
                startLocal = nowLocal - SelectedRange.Duration.Value;
                StartTimeText = startLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                EndTimeText = endLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            }
            else
            {
                if (!TryParseLocalTime(StartTimeText, out startLocal) ||
                    !TryParseLocalTime(EndTimeText, out endLocal))
                {
                    ErrorMessage = "时间格式无效，请使用 yyyy-MM-dd HH:mm:ss。";
                    return;
                }

                if (startLocal >= endLocal)
                {
                    ErrorMessage = "开始时间必须早于结束时间。";
                    return;
                }
            }

            var startMs = ToUnixMillisecondsLocal(startLocal);
            var endMs = ToUnixMillisecondsLocal(endLocal);
            var duration = endLocal - startLocal;
            var useAggregate = IsNumeric && duration > TimeSpan.FromHours(2);
            long bucketMs = useAggregate ? SelectBucketMs(endMs - startMs) : 0;
            IsBusy = true;
            try
            {
                if (useAggregate)
                {
                    var buckets = await _repository.QueryAggregatedAsync(
                        _connectionId,
                        _definition.DeviceId,
                        _definition.PointId,
                        startMs,
                        endMs,
                        bucketMs,
                        AGGREGATED_LIMIT);
                    ApplyBuckets(buckets, bucketMs);
                }
                else
                {
                    var records = await _repository.QueryRawAsync(
                        _connectionId,
                        _definition.DeviceId,
                        _definition.PointId,
                        startMs,
                        endMs,
                        RAW_LIMIT);
                    ApplyRaw(records);
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"查询点位历史失败：{ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void ApplyRaw(IReadOnlyList<PointHistoryRecord> records)
        {
            IsAggregated = false;
            Rows.Clear();
            Buckets.Clear();
            var numericRows = new List<(long TimestampMs, double Value)>();
            var numericValues = new List<double>();
            var badCount = 0;
            foreach (var record in records)
            {
                var localTime = record.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                var quality = (PointQuality)record.Quality;
                var qualityText = PointValueFormatter.FormatQuality(quality);
                Rows.Add(new PointHistoryRowViewModel(localTime, record.ValueText, qualityText, record.ErrorMessage));
                if (quality != PointQuality.Good)
                {
                    badCount++;
                }

                if (record.ValueNumber.HasValue)
                {
                    numericRows.Add((record.TimestampMs, record.ValueNumber.Value));
                    numericValues.Add(record.ValueNumber.Value);
                }
            }

            var numericRowsChronological = numericRows.OrderBy(item => item.TimestampMs).ToList();
            _plotTimestampsMs = numericRowsChronological.Select(item => item.TimestampMs).ToArray();
            _plotValues = numericRowsChronological.Select(item => item.Value).ToArray();
            HasPlotData = IsNumeric && _plotValues.Length > 0;
            PlotMessage = !IsNumeric
                ? "非数值类型点位无法绘制曲线，仅显示历史数据列表。"
                : _plotValues.Length == 0
                    ? "当前时间范围内没有可绘制的数值历史数据。"
                    : string.Empty;
            PlotDataChanged?.Invoke();

            SampleCountText = records.Count.ToString(CultureInfo.InvariantCulture);
            LatestValueText = records.Count > 0 ? records[records.Count - 1].ValueText : "--";
            BadQualityCountText = badCount.ToString(CultureInfo.InvariantCulture);
            if (numericValues.Count > 0)
            {
                MinimumValueText = FormatNumber(numericValues.Min());
                MaximumValueText = FormatNumber(numericValues.Max());
                AverageValueText = FormatNumber(numericValues.Average());
            }
            else
            {
                MinimumValueText = "--";
                MaximumValueText = "--";
                AverageValueText = "--";
            }

            var capped = records.Count >= RAW_LIMIT ? "（达到上限，显示范围内最新记录）" : string.Empty;
            ModeText = IsNumeric
                ? $"原始数据 {records.Count} 条{capped}"
                : $"原始数据 {records.Count} 条 · 非数值类型{capped}";
            StatusMessage = $"查询完成，共 {records.Count} 条记录。";
        }

        private void ApplyBuckets(IReadOnlyList<PointHistoryBucket> buckets, long bucketMs)
        {
            IsAggregated = true;
            Rows.Clear();
            Buckets.Clear();
            foreach (var bucket in buckets)
            {
                var timeText = DateTimeOffset.FromUnixTimeMilliseconds(bucket.BucketStartMs)
                    .ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                Buckets.Add(new PointHistoryBucketRowViewModel(
                    timeText,
                    FormatNumber(bucket.Average),
                    FormatNumber(bucket.Minimum),
                    FormatNumber(bucket.Maximum),
                    bucket.SampleCount.ToString(CultureInfo.InvariantCulture)));
            }

            _plotTimestampsMs = buckets.Select(bucket => bucket.BucketStartMs).ToArray();
            _plotValues = buckets.Select(bucket => bucket.Average).ToArray();
            HasPlotData = _plotValues.Length > 0;
            PlotMessage = _plotValues.Length == 0 ? "当前时间范围内没有可绘制的数值历史数据。" : string.Empty;
            PlotDataChanged?.Invoke();

            long totalSamples = 0;
            var weightedSum = 0d;
            foreach (var bucket in buckets)
            {
                totalSamples += bucket.SampleCount;
                weightedSum += bucket.Average * bucket.SampleCount;
            }

            SampleCountText = totalSamples.ToString(CultureInfo.InvariantCulture);
            LatestValueText = buckets.Count > 0 ? FormatNumber(buckets[buckets.Count - 1].Average) : "--";
            BadQualityCountText = "--";
            if (buckets.Count > 0)
            {
                MinimumValueText = FormatNumber(buckets.Min(bucket => bucket.Minimum));
                MaximumValueText = FormatNumber(buckets.Max(bucket => bucket.Maximum));
                AverageValueText = totalSamples > 0 ? FormatNumber(weightedSum / totalSamples) : "--";
            }
            else
            {
                MinimumValueText = "--";
                MaximumValueText = "--";
                AverageValueText = "--";
            }

            ModeText = $"聚合数据 · {buckets.Count} 个桶 · 桶大小 {FormatBucketSize(bucketMs)}";
            StatusMessage = $"查询完成，共 {buckets.Count} 个时间桶（{totalSamples} 条样本）。";
        }

        private void UpdateQuickRangePreview(TimeSpan duration)
        {
            var nowLocal = _timeProvider.GetUtcNow().ToLocalTime().DateTime;
            var startLocal = nowLocal - duration;
            StartTimeText = startLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            EndTimeText = nowLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static bool TryParseLocalTime(string? text, out DateTime value)
        {
            return DateTime.TryParseExact(
                text?.Trim(),
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out value);
        }

        private static long ToUnixMillisecondsLocal(DateTime localTime)
        {
            return new DateTimeOffset(DateTime.SpecifyKind(localTime, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        }

        private static long SelectBucketMs(long rangeMs)
        {
            var target = rangeMs / 1000L;
            foreach (var step in BUCKET_STEPS_MS)
            {
                if (step >= target)
                {
                    return step;
                }
            }

            return BUCKET_STEPS_MS[BUCKET_STEPS_MS.Length - 1];
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("G6", CultureInfo.InvariantCulture);
        }

        private static string FormatBucketSize(long bucketMs)
        {
            if (bucketMs >= 3600000 && bucketMs % 3600000 == 0)
            {
                return $"{bucketMs / 3600000} 小时";
            }

            if (bucketMs >= 60000 && bucketMs % 60000 == 0)
            {
                return $"{bucketMs / 60000} 分钟";
            }

            return $"{bucketMs / 1000.0:0.#} 秒";
        }
    }
}
