using Him.Alarms;
using Him.Core.Points;
using NUnit.Framework;

namespace Him.Tests.Alarms;

[TestFixture]
public class AlarmEngineTests
{
    private static readonly PointKey KEY = new PointKey("conn-1", "dev-1", "pt-1");

    [Test]
    public async Task Delay_Activates_Alarm_Only_After_Delay_And_Emits_Raised()
    {
        var time = new TestTimeProvider();
        var events = new List<AlarmEvent>();
        await using var engine = new AlarmEngine(new[] { CreateRule(delayMs: 1000) }, time);
        engine.AlarmEvent += events.Add;

        await engine.PostSamplesAsync(new[] { CreateSample(81, time, 1) });
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot().ContainsKey(KEY), Is.False);

        time.Advance(TimeSpan.FromMilliseconds(500));
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot().ContainsKey(KEY), Is.False);

        time.Advance(TimeSpan.FromMilliseconds(500));
        await engine.FlushAsync();

        var snapshot = engine.GetSnapshot()[KEY];
        Assert.That(snapshot.Status, Is.EqualTo(PointAlarmStatus.ActiveUnacknowledged));
        Assert.That(snapshot.Level, Is.EqualTo(AlarmLevel.High));
        Assert.That(snapshot.ThresholdKind, Is.EqualTo(AlarmThresholdKind.High));
        Assert.That(events.Count(e => e.EventType == AlarmEventType.Raised), Is.EqualTo(1));
    }

    [Test]
    public async Task Value_Returning_Before_Delay_Cancels_Pending_Alarm()
    {
        var time = new TestTimeProvider();
        var events = new List<AlarmEvent>();
        await using var engine = new AlarmEngine(new[] { CreateRule(delayMs: 1000) }, time);
        engine.AlarmEvent += events.Add;

        await engine.PostSamplesAsync(new[] { CreateSample(81, time, 1) });
        await engine.FlushAsync();
        time.Advance(TimeSpan.FromMilliseconds(500));
        await engine.PostSamplesAsync(new[] { CreateSample(79, time, 2) });
        await engine.FlushAsync();
        time.Advance(TimeSpan.FromMilliseconds(1000));
        await engine.FlushAsync();

        Assert.That(engine.GetSnapshot(), Is.Empty);
        Assert.That(events, Is.Empty);
    }

    [Test]
    public async Task Deadband_Hysteresis_Latch_And_Acknowledge_Flow()
    {
        var time = new TestTimeProvider();
        var events = new List<AlarmEvent>();
        await using var engine = new AlarmEngine(new[] { CreateRule(deadband: 5, delayMs: 0, latch: true) }, time);
        engine.AlarmEvent += events.Add;

        await engine.PostSamplesAsync(new[] { CreateSample(81, time, 1) });
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot()[KEY].Status, Is.EqualTo(PointAlarmStatus.ActiveUnacknowledged));

        await engine.PostSamplesAsync(new[] { CreateSample(76, time, 2) });
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot()[KEY].Status, Is.EqualTo(PointAlarmStatus.ActiveUnacknowledged));

        await engine.PostSamplesAsync(new[] { CreateSample(74, time, 3) });
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot()[KEY].Status, Is.EqualTo(PointAlarmStatus.ReturnedUnacknowledged));

        Assert.That(await engine.AcknowledgeAsync(KEY), Is.True);
        Assert.That(engine.GetSnapshot(), Is.Empty);
        Assert.That(events.Select(e => e.EventType), Is.EqualTo(new[]
        {
            AlarmEventType.Raised,
            AlarmEventType.Returned,
            AlarmEventType.Acknowledged,
            AlarmEventType.Cleared
        }));
    }

    [Test]
    public async Task NonLatching_Alarm_Clears_Immediately_When_Value_Returns()
    {
        var time = new TestTimeProvider();
        await using var engine = new AlarmEngine(new[] { CreateRule(delayMs: 0, latch: false) }, time);

        await engine.PostSamplesAsync(new[] { CreateSample(81, time, 1) });
        await engine.FlushAsync();
        await engine.PostSamplesAsync(new[] { CreateSample(75, time, 2) });
        await engine.FlushAsync();

        Assert.That(engine.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task Acknowledge_Active_Alarm_Sets_Acknowledged_Status()
    {
        var time = new TestTimeProvider();
        await using var engine = new AlarmEngine(new[] { CreateRule(delayMs: 0, latch: true) }, time);

        await engine.PostSamplesAsync(new[] { CreateSample(81, time, 1) });
        await engine.FlushAsync();
        Assert.That(await engine.AcknowledgeAsync(KEY), Is.True);
        Assert.That(engine.GetSnapshot()[KEY].Status, Is.EqualTo(PointAlarmStatus.ActiveAcknowledged));
        Assert.That(await engine.AcknowledgeAsync(KEY), Is.True);
        Assert.That(await engine.AcknowledgeAsync(new PointKey("x", "y", "z")), Is.False);

        await engine.PostSamplesAsync(new[] { CreateSample(70, time, 2) });
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot(), Is.Empty);
    }

    [Test]
    public async Task Highest_Threshold_Is_Selected_And_Escalation_Resets_Acknowledged()
    {
        var time = new TestTimeProvider();
        var events = new List<AlarmEvent>();
        var thresholds = new[]
        {
            new AlarmThresholdRule(AlarmThresholdKind.High, 80, AlarmLevel.High),
            new AlarmThresholdRule(AlarmThresholdKind.HighHigh, 100, AlarmLevel.Critical)
        };
        var rule = new PointAlarmRule(KEY, thresholds, 0, 0, true);
        await using var engine = new AlarmEngine(new[] { rule }, time);
        engine.AlarmEvent += events.Add;

        await engine.PostSamplesAsync(new[] { CreateSample(81, time, 1) });
        await engine.FlushAsync();
        Assert.That(engine.GetSnapshot()[KEY].Level, Is.EqualTo(AlarmLevel.High));
        Assert.That(await engine.AcknowledgeAsync(KEY), Is.True);
        Assert.That(engine.GetSnapshot()[KEY].Status, Is.EqualTo(PointAlarmStatus.ActiveAcknowledged));

        await engine.PostSamplesAsync(new[] { CreateSample(101, time, 2) });
        await engine.FlushAsync();
        var escalated = engine.GetSnapshot()[KEY];
        Assert.That(escalated.Level, Is.EqualTo(AlarmLevel.Critical));
        Assert.That(escalated.ThresholdKind, Is.EqualTo(AlarmThresholdKind.HighHigh));
        Assert.That(escalated.Status, Is.EqualTo(PointAlarmStatus.ActiveUnacknowledged));
        Assert.That(events.Any(e => e.EventType == AlarmEventType.Escalated), Is.True);

        await engine.PostSamplesAsync(new[] { CreateSample(90, time, 3) });
        await engine.FlushAsync();
        var deescalated = engine.GetSnapshot()[KEY];
        Assert.That(deescalated.Level, Is.EqualTo(AlarmLevel.High));
        Assert.That(deescalated.Status, Is.EqualTo(PointAlarmStatus.ActiveUnacknowledged));
    }

    private static PointAlarmRule CreateRule(double deadband = 0, int delayMs = 0, bool latch = true)
    {
        return new PointAlarmRule(
            KEY,
            new[] { new AlarmThresholdRule(AlarmThresholdKind.High, 80, AlarmLevel.High) },
            deadband,
            delayMs,
            latch);
    }

    private static PointSample CreateSample(double value, TestTimeProvider time, long sequence)
    {
        return new PointSample(
            KEY.ConnectionId,
            KEY.DeviceId,
            KEY.PointId,
            "温度",
            "℃",
            PointValueKind.Float64,
            PointValue.FromDouble(value),
            PointQuality.Good,
            time.GetUtcNow().UtcDateTime,
            sequence,
            TimeSpan.FromMilliseconds(1));
    }
}
