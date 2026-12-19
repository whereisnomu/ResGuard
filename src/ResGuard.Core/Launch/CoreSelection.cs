using System.Globalization;

namespace ResGuard.Core.Launch;

/// <summary>Parses core filters such as "0-3,8,10" against a processor count.</summary>
public static class CoreSelection
{
    public static IReadOnlyList<int> Parse(string text, int totalLogicalProcessors)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(totalLogicalProcessors, 1);

        var selected = new SortedSet<int>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int dash = part.IndexOf('-');
            if (dash > 0)
            {
                int start = ParseIndex(part[..dash]);
                int end = ParseIndex(part[(dash + 1)..]);
                if (start > end)
                {
                    throw new ArgumentException($"Invalid core range '{part}'.", nameof(text));
                }

                for (int core = start; core <= end; core++)
                {
                    selected.Add(core);
                }
            }
            else
            {
                selected.Add(ParseIndex(part));
            }
        }

        if (selected.Count == 0)
        {
            throw new ArgumentException("Core filter is empty.", nameof(text));
        }

        int invalid = selected.FirstOrDefault(
            core => core < 0 || core >= totalLogicalProcessors,
            int.MinValue);
        if (invalid != int.MinValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(text),
                invalid,
                $"Core must be in 0..{totalLogicalProcessors - 1}.");
        }

        return selected.ToList();
    }

    private static int ParseIndex(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new ArgumentException($"'{text}' is not a number.", nameof(text));
}
