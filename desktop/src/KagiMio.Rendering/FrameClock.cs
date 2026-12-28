using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Rendering;
using Microsoft.Win32.SafeHandles;

namespace KagiMio.Rendering;

// Win32 software rendering normally uses overlapping ThreadPool timer callbacks.
// A single slightly late frame can consume two timer periods. Schedule against a
// monotonic deadline instead and start the next frame immediately after an overrun.
internal sealed class FrameClock : IRenderTimer
{
    private sealed record Pacing(int Limit, bool Sync);
    private volatile Pacing _pacing = new(60, false);
    private int _submitted;
    private readonly object _gate = new();
    private Action<TimeSpan>? _tick;
    private Thread? _thread;
    public bool RunsInBackground => true;

    internal static int ResolveLimit(int requested, int displayHz, bool sync)
    {
        int refresh = displayHz is >= 1 and <= 1000 ? displayHz : 60;
        int limit = requested switch { 0 => refresh, 90 or 120 => requested, _ => 60 };
        return sync ? Math.Min(limit, refresh) : limit;
    }

    internal void SetPacing(int limit, int displayHz, bool sync)
        => _pacing = new Pacing(ResolveLimit(limit, displayHz, sync), sync);

    internal bool Sync => _pacing.Sync;

    // Mark actual drawing only. Avoid forcing DWM synchronization for an idle
    // compositor or waiting twice when the GPU already syncs the buffer swap.
    internal void OnDraw(bool usesSwapInterval)
        => Interlocked.Or(ref _submitted, usesSwapInterval ? 1 : 2);

    public event Action<TimeSpan> Tick
    {
        add
        {
            lock (_gate)
            {
                _tick += value;
                if (_thread is not null) return;
                _thread = new Thread(Run) { IsBackground = true, Name = "KagiMio compositor", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
        }
        remove { lock (_gate) _tick -= value; }
    }

    internal static long NextDeadline(long deadline, long now, long interval)
        => Math.Max(deadline + interval, now);

    private void Run()
    {
        using var timer = CreateWaitableTimerExW(0, null, 2 /* CREATE_WAITABLE_TIMER_HIGH_RESOLUTION */, 0x100002);
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 60;
        long lastDraw = deadline;
        while (true)
        {
            long remaining = deadline - Stopwatch.GetTimestamp();
            if (remaining > 0)
            {
                long due = -Math.Max(1, remaining * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
                if (timer.IsInvalid || !SetWaitableTimer(timer, ref due, 0, 0, 0, false) || WaitForSingleObject(timer, 100) != 0)
                    Thread.Sleep(TimeSpan.FromTicks(-due));
            }

            Action<TimeSpan>? tick;
            lock (_gate)
            {
                tick = _tick;
                if (tick is null)
                {
                    _thread = null;
                    return;
                }
            }
            tick(Stopwatch.GetElapsedTime(0));
            var pacing = _pacing;
            var submitted = Interlocked.Exchange(ref _submitted, 0);
            if (submitted != 0)
            {
                lastDraw = Stopwatch.GetTimestamp();
                // Wait once for the desktop compositor after all windows have
                // submitted their frames. The UI thread remains free for input.
                if (pacing.Sync && (submitted & 2) != 0) _ = DwmFlush();
            }
            var now = Stopwatch.GetTimestamp();
            int rate = now - lastDraw > Stopwatch.Frequency ? Math.Min(60, pacing.Limit) : pacing.Limit;
            deadline = NextDeadline(deadline, now, Stopwatch.Frequency / rate);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period, nint callback, nint state, bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
