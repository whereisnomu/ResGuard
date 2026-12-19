namespace ResGuard.Core.Host;

/// <summary>Token search used by the GUI process picker (name and window title).</summary>
public static class ProcessSearch
{
    public static bool Matches(string processName, string? windowTitle, string? filter)
    {
        ArgumentNullException.ThrowIfNull(processName);

        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        string[] tokens = filter.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return tokens.All(token =>
            processName.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            (windowTitle?.Contains(token, StringComparison.OrdinalIgnoreCase) ?? false));
    }
}
