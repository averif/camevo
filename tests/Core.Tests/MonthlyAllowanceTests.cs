using WheelConvt.Core.Pipeline;

namespace WheelConvt.Core.Tests;

public sealed class MonthlyAllowanceTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 31, 23, 59, 59, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly string _dir = Directory.CreateTempSubdirectory().FullName;
    private string Counter => Path.Combine(_dir, "counter");

    [Fact]
    public async Task ParallelWorkersCannotOverdrawAndNewUtcMonthRenews()
    {
        using var meter = new MonthlyAllowance(Counter, _clock);
        meter.BeginBatch();
        var jobs = await Task.WhenAll(Enumerable.Range(0, 100).Select(i => Task.Run(async () =>
            await meter.TryConsumeAsync(default) ? new FileResult(i, FileOutcome.Succeeded, "output") : null)));
        Assert.Equal(30, jobs.OfType<FileResult>().Count());
        meter.Finish(new BatchSummary(jobs.OfType<FileResult>().ToArray()));
        using var reopened = new MonthlyAllowance(Counter, _clock);
        Assert.Equal(0, reopened.Remaining());
        _clock.Now = _clock.Now.AddMonths(-1);
        Assert.Equal(0, reopened.Remaining());
        _clock.Now = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(30, reopened.Remaining());
    }

    [Fact]
    public async Task MultipleOutputsAndCombinedInputsBillOnceAndUnfinishedJobsAreFree()
    {
        using var meter = new MonthlyAllowance(Counter, _clock);
        meter.BeginBatch();
        for (int i = 0; i < 4; i++)
        {
            Assert.True(await meter.TryConsumeAsync(default));
        }
        meter.Finish(new BatchSummary([new(0, FileOutcome.Succeeded, "page1"), new(0, FileOutcome.Succeeded, "page2"),
            new(1, FileOutcome.Succeeded, "combined"), new(2, FileOutcome.Succeeded),
            new(3, FileOutcome.Cancelled), new(4, FileOutcome.Failed)]));
        Assert.Equal(28, meter.Remaining());
        meter.BeginBatch();
        Assert.True(await meter.TryConsumeAsync(default));
        meter.EndBatch();
        Assert.Equal(28, meter.Remaining());
    }

    [Fact]
    public async Task ProBypassesCorruptCounterAndNeverPersistsEntitlement()
    {
        File.WriteAllText(Counter, "broken");
        using var meter = new MonthlyAllowance(Counter, _clock);
        meter.BeginBatch();
        Assert.False(await meter.TryConsumeAsync(default));
        Assert.True(meter.StorageError);
        meter.EndBatch();
        meter.IsPro = true;
        meter.BeginBatch();
        for (int i = 0; i < 50; i++)
        {
            Assert.True(await meter.TryConsumeAsync(default));
        }
        meter.Finish(new BatchSummary([new(0, FileOutcome.Succeeded, "output")]));
        Assert.Equal("broken", File.ReadAllText(Counter));
        using var fresh = new MonthlyAllowance(Counter, _clock);
        Assert.False(fresh.IsPro);
    }

    [Fact]
    public async Task ConcurrentInstancesAndCancelledReservations()
    {
        using var first = new MonthlyAllowance(Counter, _clock);
        using var other = new MonthlyAllowance(Counter, _clock);
        first.BeginBatch();
        Assert.Null(other.Remaining());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await first.TryConsumeAsync(new CancellationToken(true)));
        first.EndBatch();
        Assert.Equal(30, other.Remaining());
    }

    public void Dispose() => Directory.Delete(_dir, true);
}
