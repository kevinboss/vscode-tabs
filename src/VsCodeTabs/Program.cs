using System.ComponentModel;
using System.Diagnostics;

namespace VsCodeTabs;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\vscode-tabs", out var created);
        if (!created && !TakeOver(mutex))
            return;

        // While VS Code starts several windows the machine runs out of CPU, and the strip has to keep drawing frames.
        Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
        TabManager? manager = null;
        UiThread.Install(exception => Fail(manager, exception));
        using var owned = manager = new TabManager();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Fail(manager, e.ExceptionObject as Exception);

        TrayIcon.Show("Window Tabs", UiThread.Quit);
        manager.Start();
        _ = CommandPipe.Listen(manager);
        UiThread.Run();
        TrayIcon.Hide();
    }

    static bool TakeOver(Mutex mutex)
    {
        using var self = Process.GetCurrentProcess();
        var own = VersionOf(self);
        var running = Process
            .GetProcessesByName(self.ProcessName)
            .Where(process => process.Id != self.Id && process.SessionId == self.SessionId)
            .ToList();
        try
        {
            if (own is null || running.Count == 0 || running.Any(process => !IsOlder(process, own)))
                return false;
            if (!CommandPipe.Send("handover"))
                return false;
            try
            {
                while (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
                {
                    if (running.All(HasExited))
                        return mutex.WaitOne(0);
                }
                return true;
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
        }
        finally
        {
            foreach (var process in running)
                process.Dispose();
        }
    }

    static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    static bool IsOlder(Process process, Version own)
    {
        // VS Code deletes an older version's folder once a newer one is installed, even while that version's helper still runs.
        if (ExecutablePath(process) is { } path && !File.Exists(path))
            return true;
        return VersionOf(process) < own;
    }

    static string? ExecutablePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    static Version? VersionOf(Process process)
    {
        try
        {
            var path = ExecutablePath(process);
            if (path is null)
                return null;
            var info = FileVersionInfo.GetVersionInfo(path);
            return new Version(
                info.FileMajorPart,
                info.FileMinorPart,
                info.FileBuildPart,
                info.FilePrivatePart
            );
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    static void Fail(TabManager? manager, Exception? exception)
    {
        try
        {
            Log(exception);
        }
        finally
        {
            manager?.RestoreAll();
            UiThread.Quit();
        }
    }

    public static void Log(Exception? exception)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "vscode-tabs"
        );
        Directory.CreateDirectory(directory);
        File.AppendAllText(
            Path.Combine(directory, "error.log"),
            $"{DateTime.Now:O} {exception}{Environment.NewLine}"
        );
    }
}
