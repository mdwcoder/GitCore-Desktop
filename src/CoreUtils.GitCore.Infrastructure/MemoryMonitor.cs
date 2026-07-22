using System.Diagnostics;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Measures the main process and exposes a sustained-memory threshold.</summary>
public sealed class MemoryMonitor : IMemoryMonitor
{
    /// <summary>Configured decimal 300 MB threshold.</summary>
    public const long ThresholdBytes = 300_000_000;
    private readonly Queue<DateTimeOffset> _overThresholdSamples = new();
    private readonly int _processId = Environment.ProcessId;

    /// <summary>Gets a current process memory observation.</summary>
    public MemorySnapshot Capture()
    {
        using var process = Process.GetProcessById(_processId);
        return new MemorySnapshot(GC.GetTotalMemory(false), process.WorkingSet64, process.PrivateMemorySize64, 0, DateTimeOffset.UtcNow);
    }

    /// <summary>Records a sample and reports whether memory was above the threshold for at least 30 seconds.</summary>
    public bool IsSustainedOverThreshold(MemorySnapshot snapshot)
    {
        if (snapshot.AttributableBytes < ThresholdBytes)
        {
            _overThresholdSamples.Clear();
            return false;
        }

        _overThresholdSamples.Enqueue(snapshot.MeasuredAt);
        while (_overThresholdSamples.Count > 0 && snapshot.MeasuredAt - _overThresholdSamples.Peek() > TimeSpan.FromSeconds(30))
        {
            _overThresholdSamples.Dequeue();
        }

        return _overThresholdSamples.Count > 1 && snapshot.MeasuredAt - _overThresholdSamples.Peek() >= TimeSpan.FromSeconds(30);
    }
}
