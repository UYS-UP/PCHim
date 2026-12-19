using Him.Core.Points;
using Him.Storage;
using NUnit.Framework;

namespace Him.Tests.Storage;

[TestFixture]
public class PointStorageTests
{
    [Test]
    public async Task Enqueue_Updates_Latest_And_Publishes_Batch_Atomically()
    {
        var time = new TestTimeProvider();
        await using var storage = new PointStorage(time);
        var committed = new List<PointUpdateBatch>();
        storage.BatchCommitted += committed.Add;

        var keyA = new PointKey("conn-1", "dev-1", "pt-a");
        var keyB = new PointKey("conn-1", "dev-1", "pt-b");
        var sampleA = Sample(keyA, PointValue.FromInt32(10), 1);
        var sampleB = Sample(keyB, PointValue.FromSingle(68.5f), 1);
        var snapshotBefore = storage.GetSnapshot();

        await storage.EnqueueAsync(new PointUpdateBatch(new[] { sampleA, sampleB }));
        await storage.FlushAsync();

        Assert.That(storage.TryGet(keyA, out var currentA), Is.True);
        Assert.That(currentA.Value.GetInt32(), Is.EqualTo(10));
        Assert.That(storage.TryGet(keyB, out var currentB), Is.True);
        Assert.That(currentB.Value.GetSingle(), Is.EqualTo(68.5f));
        Assert.That(snapshotBefore.Samples, Is.Empty);
        Assert.That(committed.Count, Is.EqualTo(1));
        Assert.That(committed[0].Samples.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task Older_Timestamp_Does_Not_Overwrite_Newer_Value()
    {
        var time = new TestTimeProvider();
        await using var storage = new PointStorage(time);
        var key = new PointKey("conn-1", "dev-1", "pt-a");

        await storage.EnqueueAsync(new PointUpdateBatch(new[]
        {
            Sample(key, PointValue.FromInt32(20), 2, time.GetUtcNow().UtcDateTime)
        }));
        await storage.FlushAsync();

        var committed = 0;
        storage.BatchCommitted += _ => committed++;
        await storage.EnqueueAsync(new PointUpdateBatch(new[]
        {
            Sample(key, PointValue.FromInt32(10), 1, time.GetUtcNow().UtcDateTime.AddSeconds(-1))
        }));
        await storage.FlushAsync();

        Assert.That(storage.TryGet(key, out var current), Is.True);
        Assert.That(current.Value.GetInt32(), Is.EqualTo(20));
        Assert.That(committed, Is.EqualTo(0));
    }

    [Test]
    public async Task Same_Point_Twice_In_Batch_Keeps_Newest_By_Timestamp_And_Sequence()
    {
        var time = new TestTimeProvider();
        await using var storage = new PointStorage(time);
        var key = new PointKey("conn-1", "dev-1", "pt-a");
        var now = time.GetUtcNow().UtcDateTime;
        var accepted = new List<PointSample>();
        storage.BatchCommitted += batch => accepted.AddRange(batch.Samples);

        await storage.EnqueueAsync(new PointUpdateBatch(new[]
        {
            Sample(key, PointValue.FromInt32(1), 1, now),
            Sample(key, PointValue.FromInt32(2), 2, now),
            Sample(key, PointValue.FromInt32(3), 1, now.AddMilliseconds(-1))
        }));
        await storage.FlushAsync();

        Assert.That(storage.TryGet(key, out var current), Is.True);
        Assert.That(current.Value.GetInt32(), Is.EqualTo(2));
        Assert.That(accepted.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task Snapshot_Is_Isolated_From_Subsequent_Swaps()
    {
        var time = new TestTimeProvider();
        await using var storage = new PointStorage(time);
        var key = new PointKey("conn-1", "dev-1", "pt-a");

        await storage.EnqueueAsync(new PointUpdateBatch(new[]
        {
            Sample(key, PointValue.FromInt32(1), 1)
        }));
        await storage.FlushAsync();
        var oldSnapshot = storage.GetSnapshot();

        await storage.EnqueueAsync(new PointUpdateBatch(new[]
        {
            Sample(key, PointValue.FromInt32(2), 2)
        }));
        await storage.FlushAsync();

        Assert.That(oldSnapshot.Samples[key].Value.GetInt32(), Is.EqualTo(1));
        Assert.That(storage.GetSnapshot().Samples[key].Value.GetInt32(), Is.EqualTo(2));
        Assert.That(storage.GetSnapshot().TakenAtUtc, Is.EqualTo(time.GetUtcNow()));
    }

    [Test]
    public async Task Enqueue_Null_Throws()
    {
        await using var storage = new PointStorage(new TestTimeProvider());
        Assert.ThrowsAsync<ArgumentNullException>(async () => await storage.EnqueueAsync(null!));
    }

    private static PointSample Sample(PointKey key, PointValue value, long sequence, DateTime? timestamp = null)
    {
        return new PointSample(
            key.ConnectionId,
            key.DeviceId,
            key.PointId,
            key.PointId,
            string.Empty,
            value.Kind,
            value,
            PointQuality.Good,
            timestamp ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            sequence,
            TimeSpan.FromMilliseconds(1));
    }
}
