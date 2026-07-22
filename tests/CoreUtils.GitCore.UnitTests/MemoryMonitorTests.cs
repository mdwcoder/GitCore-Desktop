using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests sustained-memory alert behavior independently of process sampling.</summary>
public sealed class MemoryMonitorTests
{
    [Fact]
    public void RequiresThirtySecondsAboveThresholdAndResetsBelowIt()
    {
        var monitor = new MemoryMonitor();
        var start = DateTimeOffset.UtcNow;
        var high = MemoryMonitor.ThresholdBytes + 1;

        Assert.False(monitor.IsSustainedOverThreshold(new MemorySnapshot(0, high, high, 0, start)));
        Assert.True(monitor.IsSustainedOverThreshold(new MemorySnapshot(0, high, high, 0, start.AddSeconds(30))));
        Assert.False(monitor.IsSustainedOverThreshold(new MemorySnapshot(0, high - 1, high - 1, 0, start.AddSeconds(35))));
    }
}
