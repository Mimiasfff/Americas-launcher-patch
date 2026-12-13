// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;

namespace AmericasLauncher.Services;

internal sealed class PlayRun(string name, long started)
{
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(2);
    private TimeSpan _elapsed;
    private long _counted = started;

    public string Name { get; } = name;
    public long Seconds => (long)Math.Round(_elapsed.TotalSeconds);

    public long Count(long now)
    {
        if (now <= _counted) return 0;
        var gap = Stopwatch.GetElapsedTime(_counted, now);
        _counted = now;
        var before = Seconds;
        _elapsed += gap > MaxGap ? MaxGap : gap;
        return Seconds - before;
    }
}
