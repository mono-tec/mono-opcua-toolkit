namespace PcStatusMonitor;

internal static class ClockLayout
{
    public static DateTimeField[] Bind(string[] layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Length != 8) throw new ArgumentException("DateTimeLayout must contain exactly eight fields.");

        var names = Enum.GetValues<DateTimeField>().ToDictionary(value => value.ToString(), StringComparer.Ordinal);
        var fields = new DateTimeField[8];
        for (int index = 0; index < fields.Length; index++)
        {
            if (layout[index] is not string name || !names.TryGetValue(name, out fields[index]))
                throw new ArgumentException($"DateTimeLayout contains an unsupported field at index {index}.");
        }

        return fields;
    }
}
