using ResGuard.Core.Host;

namespace ResGuard.Tests;

internal static class ShortcutTests
{
    public static void Run(TestRunner runner)
    {
        runner.Run("shortcuts: creates a .lnk through IShellLinkW", () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), $"resguard-shortcut-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                string linkPath = Path.Combine(directory, "test.lnk");
                string targetPath = Path.Combine(Environment.SystemDirectory, "cmd.exe");

                Exception? failure = null;
                var thread = new Thread(() =>
                {
                    try
                    {
                        ShortcutFactory.Create(
                            linkPath,
                            targetPath,
                            arguments: "/d /c exit 7",
                            workingDirectory: directory,
                            description: "ResGuard test shortcut");
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                thread.Join();

                if (failure is not null)
                {
                    throw failure;
                }

                Assert.True(File.Exists(linkPath), "Shortcut file was not created.");
                Assert.True(new FileInfo(linkPath).Length > 0, "Shortcut file is empty.");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        });
    }
}
