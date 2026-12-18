namespace ResGuard.Tests;

internal sealed class TestRunner
{
    private int _passed;
    private int _failed;

    public void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
        }
    }

    public int ExitCode
    {
        get
        {
            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }
    }
}

internal static class Assert
{
    public static void Equal<T>(T expected, T actual, string? because = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'. {because}");
        }
    }

    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void Throws<TException>(Action action, string? because = null)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Expected {typeof(TException).Name}, got {ex.GetType().Name}. {because}", ex);
        }

        throw new InvalidOperationException(
            $"Expected {typeof(TException).Name}, but nothing was thrown. {because}");
    }
}
