namespace WorkspaceHost;

public sealed class TeamTimer
{
    public string Name { get; set; } = "Timer";
    public int DurationSeconds { get; set; } = 1800;
    public double RemainingSeconds { get; set; } = 1800;
    public DateTimeOffset? DeadlineUtc { get; set; }

    public double Remaining(DateTimeOffset now) => Math.Max(0,
        DeadlineUtc is { } deadline ? (deadline - now).TotalSeconds : RemainingSeconds);

    public void Start(DateTimeOffset now)
    {
        if (DeadlineUtc != null) return;
        if (RemainingSeconds <= 0) RemainingSeconds = DurationSeconds;
        DeadlineUtc = now.AddSeconds(RemainingSeconds);
    }

    public void Pause(DateTimeOffset now)
    {
        RemainingSeconds = Remaining(now);
        DeadlineUtc = null;
    }

    public void Reset()
    {
        DeadlineUtc = null;
        RemainingSeconds = DurationSeconds;
    }

    public bool Complete(DateTimeOffset now)
    {
        if (DeadlineUtc == null || Remaining(now) > 0) return false;
        DeadlineUtc = null;
        RemainingSeconds = 0;
        return true;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 100 || DurationSeconds is < 1 or > 604800 ||
            !double.IsFinite(RemainingSeconds) || RemainingSeconds < 0 || RemainingSeconds > DurationSeconds)
            throw new System.IO.InvalidDataException("A timer needs a name and a duration between one second and seven days.");
    }
}
