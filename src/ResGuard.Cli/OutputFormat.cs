using System.Globalization;

namespace ResGuard.Cli;

internal static class OutputFormat
{
    public static string CoreList(IReadOnlyList<int> cores)
    {
        int[] sorted = cores.Distinct().OrderBy(core => core).ToArray();
        if (sorted.Length == 0)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        int start = sorted[0];
        int end = sorted[0];
        for (int index = 1; index < sorted.Length; index++)
        {
            if (sorted[index] == end + 1)
            {
                end = sorted[index];
                continue;
            }

            parts.Add(FormatRange(start, end));
            start = end = sorted[index];
        }

        parts.Add(FormatRange(start, end));
        return string.Join(", ", parts);
    }

    private static string FormatRange(int start, int end)
    {
        return start == end
            ? start.ToString(CultureInfo.InvariantCulture)
            : $"{start.ToString(CultureInfo.InvariantCulture)}-{end.ToString(CultureInfo.InvariantCulture)}";
    }
}
