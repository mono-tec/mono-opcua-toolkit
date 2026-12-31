namespace PcStatusMonitor;

internal static class LocalClockWords
{
    public static ushort[] Encode(DateTimeOffset localTime, DateTimeField[] layout) => layout.Select(field => (ushort)(field switch
    {
        DateTimeField.Year => localTime.Year,
        DateTimeField.Month => localTime.Month,
        DateTimeField.Day => localTime.Day,
        DateTimeField.Hour => localTime.Hour,
        DateTimeField.Minute => localTime.Minute,
        DateTimeField.Second => localTime.Second,
        DateTimeField.Millisecond => localTime.Millisecond,
        DateTimeField.SundayZero => (int)localTime.DayOfWeek,
        DateTimeField.MondayOne => localTime.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)localTime.DayOfWeek,
        DateTimeField.Zero => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(layout))
    })).ToArray();
}
