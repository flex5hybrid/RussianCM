namespace Content.Shared.CMU14.PlanetSky;

/// <summary>All boundaries are measured from round start, including after a delayed update.</summary>
public static class CMUColonyClock
{
    public static readonly TimeSpan Day = TimeSpan.FromMinutes(15);
    public const int ShiftsPerDay = 3;
    public static readonly TimeSpan Shift = Day / ShiftsPerDay;
    public const int StartingDebtPeriod = 2;

    public static int ShiftIndex(TimeSpan elapsed) => (int) (Math.Max(0, elapsed.Ticks) / Shift.Ticks);

    public static float SolarTime(TimeSpan elapsed)
    {
        var ticks = Math.Max(0, elapsed.Ticks) % Day.Ticks;
        return (float) ((0.2 + (double) ticks / Day.Ticks) % 1);
    }

    public static TimeSpan NextShift(TimeSpan start, TimeSpan now, int seconds)
    {
        var shifts = Math.Max(1, (int) Math.Ceiling(seconds / Shift.TotalSeconds));
        return start + Shift * (ShiftIndex(now - start) + shifts);
    }

    public static bool StartingDebtDue(int completedDays) =>
        completedDays > 0 && completedDays % StartingDebtPeriod == 0;
}
