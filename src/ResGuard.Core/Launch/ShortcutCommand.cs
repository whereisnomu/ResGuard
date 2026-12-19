using System.Globalization;
using System.Text;
using ResGuard.Core.Jobs;

namespace ResGuard.Core.Launch;

/// <summary>Builds the command line stored in a generated shortcut.</summary>
public static class ShortcutCommand
{
    public static string Build(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var builder = new StringBuilder();
        builder.Append("--launch ").Append(ProcessLauncher.QuoteArgument(plan.Options.ExecutablePath));

        if (plan.AffinityRestricted)
        {
            builder.Append(" --cores ").Append(string.Join(',', plan.Options.CoreIndices));
        }

        if (plan.Options.CpuPercent is double cpu)
        {
            builder.Append(" --cpu-percent ").Append(cpu.ToString(CultureInfo.InvariantCulture));
        }

        if (plan.JobMemoryLimitBytes > 0)
        {
            builder.Append(" --ram-mb ")
                .Append((plan.JobMemoryLimitBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture));
        }

        if (plan.ProcessMemoryLimitBytes > 0)
        {
            builder.Append(" --process-memory-mb ")
                .Append((plan.ProcessMemoryLimitBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture));
        }

        if (plan.Limits.KillOnJobClose)
        {
            builder.Append(" --kill-on-close");
        }

        if (plan.Priority is JobPriority priority && priority != JobPriority.Normal)
        {
            builder.Append(" --priority ").Append(JobPriorityMap.ToCliValue(priority));
        }

        return builder.ToString();
    }
}
