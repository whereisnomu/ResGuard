using ResGuard.Core.Launch;

namespace ResGuard.Tests;

internal static class ProcessLauncherTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("quoting: simple arguments stay untouched", () =>
        {
            Assert.Equal("simple", ProcessLauncher.QuoteArgument("simple"));
            Assert.Equal(@"C:\Windows\System32", ProcessLauncher.QuoteArgument(@"C:\Windows\System32"));
        });

        runner.Run("quoting: empty and spaced arguments are quoted", () =>
        {
            Assert.Equal("\"\"", ProcessLauncher.QuoteArgument(string.Empty));
            Assert.Equal("\"a b\"", ProcessLauncher.QuoteArgument("a b"));
        });

        runner.Run("quoting: trailing backslashes are doubled before the closing quote", () =>
        {
            Assert.Equal("\"a b\\\\\"", ProcessLauncher.QuoteArgument("a b\\"));
        });

        runner.Run("quoting: embedded quotes are escaped", () =>
        {
            Assert.Equal("\"say \\\"hi\\\"\"", ProcessLauncher.QuoteArgument("say \"hi\""));
        });

        runner.Run("quoting: a full command line quotes the executable", () =>
        {
            string commandLine = ProcessLauncher.BuildCommandLine(
                @"C:\Program Files\App\app.exe",
                ["--flag", "a b"]);
            Assert.Equal("\"C:\\Program Files\\App\\app.exe\" --flag \"a b\"", commandLine);
        });
    }
}
