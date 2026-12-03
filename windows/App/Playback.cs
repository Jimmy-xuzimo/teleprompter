using System.Diagnostics;

namespace Teleprompter;

public enum PlayMode { Paused, Countdown, Playing, Ended }

public sealed class Playback(Func<double>? now = null)
{
    private readonly Func<double> time = now ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    private double position;
    private double started;
    private double accumulated;
    private double countdownUntil;

    public PlayMode Mode { get; private set; }
    public bool Black { get; private set; }
    public bool Manual { get; private set; }
    public bool Ready { get; private set; }
    public double Speed { get; private set; } = 64;
    public double Max { get; private set; }
    public double Line { get; private set; } = 100;
    public double Page { get; private set; } = 600;
    public double Position => Math.Clamp(position + (Mode == PlayMode.Playing && Ready && !Manual ? (time() - started) * Speed : 0), 0, Max);
    public double Elapsed => accumulated + (Mode == PlayMode.Playing ? Math.Max(0, time() - started) : 0);
    public int Countdown => Mode == PlayMode.Countdown ? Math.Max(0, (int)Math.Ceiling(countdownUntil - time())) : 0;

    public void SetManual(bool value)
    {
        if (value != Manual) Pause();
        Manual = value;
    }

    public void SetSpeed(double speed)
    {
        CommitClock();
        if (double.IsFinite(speed) && speed > 0) Speed = speed;
    }

    public void Reset()
    {
        Mode = PlayMode.Paused;
        Ready = false;
        position = 0;
        accumulated = 0;
        Max = 0;
    }

    public void PrepareLayout()
    {
        CommitClock();
        Ready = false;
    }

    public void SetLayout(double max, double line, double page, double target)
    {
        Max = Math.Max(0, max);
        Line = Math.Max(1, line);
        Page = Math.Max(Line, page);
        position = Math.Clamp(target, 0, Max);
        CommitClock();
        Ready = true;
    }

    public void Toggle(int countdown)
    {
        if (Mode is PlayMode.Playing or PlayMode.Countdown) { Pause(); return; }
        if (!Ready || Black) return;
        if (position >= Max)
        {
            position = 0;
            accumulated = 0;
        }
        if (countdown > 0)
        {
            countdownUntil = time() + countdown;
            Mode = PlayMode.Countdown;
        }
        else Start(time());
    }

    public void Tick()
    {
        if (Mode == PlayMode.Countdown && time() >= countdownUntil) Start(countdownUntil);
        if (Mode == PlayMode.Playing && Ready && !Manual && Position >= Max)
        {
            var overflow = Math.Max(0, (time() - started) - (Max - position) / Speed);
            CommitClock();
            accumulated = Math.Max(0, accumulated - overflow);
            Mode = PlayMode.Ended;
        }
    }

    public void Pause()
    {
        CommitClock();
        Mode = PlayMode.Paused;
    }

    public void SetBlack(bool value)
    {
        Pause();
        Black = value;
    }

    public void Seek(double target)
    {
        if (!Ready) return;
        if (Mode is PlayMode.Countdown or PlayMode.Ended) Pause();
        CommitClock();
        position = Math.Clamp(target, 0, Max);
        if (position == Max && Mode == PlayMode.Playing)
            Mode = PlayMode.Ended;
    }

    private void Start(double start)
    {
        started = start;
        Mode = PlayMode.Playing;
    }

    private void CommitClock()
    {
        position = Position;
        accumulated = Elapsed;
        started = time();
    }
}
