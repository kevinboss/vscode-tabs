using System.Diagnostics;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VsCodeTabs.Tests;

public sealed class WinTests
{
    [Fact]
    public void A_window_reports_the_executable_of_its_process()
    {
        using var window = new TestWindow();

        Assert.Equal(Environment.ProcessPath, Win.ProcessPath(window.Handle), ignoreCase: true);
    }

    sealed class TestWindow() : Win32Window(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW);

    [Fact]
    public void An_exited_process_has_no_path()
    {
        using var process = Process.Start(
            new ProcessStartInfo("cmd.exe", "/c exit")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            }
        )!;
        process.WaitForExit();

        Assert.Null(Win.ProcessPathOf((uint)process.Id));
    }
}
