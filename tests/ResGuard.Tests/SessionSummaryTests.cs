using ResGuard.Core.Sessions;

namespace ResGuard.Tests;

internal static class SessionSummaryTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("sessions: idle and running summaries", () =>
        {
            SessionSummary idle = SessionSummary.From(0);
            Assert.True(idle.IsIdle, "Zero sessions is idle.");
            Assert.True(!idle.CanStopAll, "Nothing to stop when idle.");

            SessionSummary running = SessionSummary.From(3);
            Assert.True(!running.IsIdle, "Three sessions is not idle.");
            Assert.True(running.CanStopAll, "Running sessions can be stopped.");
            Assert.Equal(3, running.RunningCount);
            Assert.Equal(StatusTone.Running, running.Tone);
            Assert.Equal(StatusTone.Idle, idle.Tone);
        });

        runner.Run("sessions: negative count is rejected", () =>
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => SessionSummary.From(-1));
        });

        runner.Run("sessions: controls follow the running count", () =>
        {
            SessionControls idle = SessionControls.From(0);
            Assert.True(idle.StartEnabled && idle.AttachEnabled, "Start and attach stay available.");
            Assert.True(!idle.StopAllEnabled, "Nothing to stop when idle.");

            SessionControls running = SessionControls.From(2);
            Assert.True(running.StopAllEnabled, "Running sessions enable stop-all.");

            Assert.Throws<ArgumentOutOfRangeException>(() => SessionControls.From(-1));
        });
    }
}
