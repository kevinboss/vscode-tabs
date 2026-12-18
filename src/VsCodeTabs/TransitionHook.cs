using System.Security.Cryptography;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace VsCodeTabs;

/// <summary>
/// Hooks into the watched VS Code processes to keep their new windows out of sight until the helper has placed them.
/// The helper itself only learns of a new window after VS Code has shown it at its own default size, too late to stop it from showing up above the tab strip.
/// </summary>
internal sealed unsafe class TransitionHook : IDisposable
{
    public const string LibraryName = "vscode-tabs-hook.dll";

    static readonly uint RevealMessage = PInvoke.RegisterWindowMessage("VsCodeTabs.Reveal");

    readonly FreeLibrarySafeHandle? library;
    readonly delegate* unmanaged[Stdcall]<
        HWINEVENTHOOK,
        uint,
        HWND,
        int,
        int,
        uint,
        uint,
        void> callback;
    readonly Dictionary<uint, (uint ThreadId, HWINEVENTHOOK Hook)> watched = [];

    public TransitionHook(string directory)
    {
        var path = LoadableCopy(Path.Combine(directory, LibraryName));
        if (path is null)
            return;
        library = PInvoke.LoadLibrary(path);
        if (library.IsInvalid)
            return;
        callback = (delegate* unmanaged[Stdcall]<
            HWINEVENTHOOK,
            uint,
            HWND,
            int,
            int,
            uint,
            uint,
            void>)
            PInvoke.GetProcAddress(library, "OnWinEvent").Value;
    }

    /// <summary>
    /// Copies the library to a folder of the helper's own and returns the copy's path.
    /// VS Code keeps the library loaded until it exits, and loaded from the extension's folder it would keep that folder from being replaced.
    /// </summary>
    static string? LoadableCopy(string source)
    {
        if (!File.Exists(source))
            return null;
        try
        {
            var content = File.ReadAllBytes(source);
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "vscode-tabs",
                "hook"
            );
            var copy = Path.Combine(
                folder,
                Convert.ToHexString(SHA256.HashData(content))[..16] + ".dll"
            );
            Directory.CreateDirectory(folder);
            if (!File.Exists(copy))
            {
                var partial = $"{copy}.{Environment.ProcessId}.tmp";
                File.WriteAllBytes(partial, content);
                try
                {
                    File.Move(partial, copy, overwrite: false);
                }
                catch (IOException) when (File.Exists(copy))
                {
                    TryDelete(partial);
                }
            }
            foreach (var old in Directory.EnumerateFiles(folder).Where(file => file != copy))
                TryDelete(old);
            return copy;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return source;
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { }
    }

    /// <summary>Watches exactly these VS Code processes from now on, each on the thread that creates its windows.</summary>
    public void WatchOnly(IEnumerable<(uint ProcessId, uint ThreadId)> owners)
    {
        if (library is null || callback == null)
            return;
        var wanted = owners.Where(owner => owner.ProcessId != 0 && owner.ThreadId != 0).ToHashSet();
        foreach (
            var (processId, watch) in watched
                .Where(entry => !wanted.Contains((entry.Key, entry.Value.ThreadId)))
                .ToList()
        )
        {
            PInvoke.UnhookWinEvent(watch.Hook);
            watched.Remove(processId);
        }
        foreach (
            var (processId, threadId) in wanted.Where(owner =>
                !watched.ContainsKey(owner.ProcessId)
            )
        )
        {
            var hook = PInvoke.SetWinEventHook(
                PInvoke.EVENT_OBJECT_CREATE,
                PInvoke.EVENT_OBJECT_SHOW,
                (HMODULE)library.DangerousGetHandle(),
                callback,
                processId,
                threadId,
                PInvoke.WINEVENT_INCONTEXT
            );
            if (hook != default)
                watched[processId] = (threadId, hook);
        }
    }

    /// <summary>
    /// Shows a window the library cloaked. Safe to call from any thread.
    /// Only VS Code's own process may uncloak it, so the library listens for this message there, and shows it on its own after 1.5 seconds.
    /// </summary>
    public static void Reveal(HWND hwnd)
    {
        if (Win.IsCloakedByOwner(hwnd))
            PInvoke.PostMessage(hwnd, RevealMessage, default, default);
    }

    public void Dispose()
    {
        WatchOnly([]);
        library?.Dispose();
    }
}
