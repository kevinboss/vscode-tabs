using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Threading.Channels;
using Windows.Win32;

namespace VsCodeTabs;

internal static class CommandPipe
{
    const int OwnerTimeoutMilliseconds = 250;
    const int NewWindowTimeoutMilliseconds = 1000;
    const int MinRetryMilliseconds = 100;
    const int MaxRetryMilliseconds = 5000;

    sealed record Listener(Channel<string> Outbox, string? Executable);

    static readonly string Name = $"vscode-tabs-{Environment.UserName}";
    static readonly ConcurrentDictionary<NamedPipeServerStream, Listener> Listeners = new();
    static readonly ConcurrentDictionary<int, TaskCompletionSource> Requests = new();
    static int lastRequest;

    public static async Task Listen(TabManager manager)
    {
        var ui = SynchronizationContext.Current
            ?? throw new InvalidOperationException("Listen must start on the UI thread.");
        var retryDelay = 0;
        while (true)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    Name,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
                );
                await server.WaitForConnectionAsync().ConfigureAwait(false);
                retryDelay = 0;
                _ = Serve(server, manager, ui);
            }
            catch (Exception exception)
            {
                server?.Dispose();
                if (retryDelay == 0)
                    TryLog(exception);
                retryDelay = Math.Clamp(retryDelay * 2, MinRetryMilliseconds, MaxRetryMilliseconds);
                await Task.Delay(retryDelay).ConfigureAwait(false);
            }
        }
    }

    static void TryLog(Exception exception)
    {
        try
        {
            Program.Log(exception);
        }
        catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
        { }
    }

    static async Task Serve(
        NamedPipeServerStream server,
        TabManager manager,
        SynchronizationContext ui
    )
    {
        using (server)
        using (var reader = new StreamReader(server, leaveOpen: true))
        {
            var line = await reader.ReadLineAsync().ConfigureAwait(false) ?? "";
            var executable = PInvoke.GetNamedPipeClientProcessId(
                server.SafePipeHandle,
                out var processId
            )
                ? Win.ProcessPathOf(processId)
                : null;
            if (line != "listen")
            {
                ui.Post(_ => Run(line, executable, manager), null);
                return;
            }

            var listener = new Listener(
                Channel.CreateUnbounded<string>(
                    new UnboundedChannelOptions { SingleReader = true }
                ),
                executable
            );
            Listeners[server] = listener;
            var pump = Pump(server, listener);
            try
            {
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } reply)
                {
                    if (reply.StartsWith("theme ", StringComparison.Ordinal))
                    {
                        var hints = ThemeHints.Parse(reply["theme ".Length..]);
                        if (executable is not null)
                            ui.Post(_ => manager.SetThemeHints(server, executable, hints), null);
                    }
                    else if (reply.StartsWith("title ", StringComparison.Ordinal))
                    {
                        if (reply["title ".Length..].Split('\t') is [var appName, var separator])
                            ui.Post(
                                _ =>
                                    manager.SetHostTitle(
                                        server,
                                        new TitleFormat(appName, separator)
                                    ),
                                null
                            );
                    }
                    else if (reply.StartsWith("prompt ", StringComparison.Ordinal))
                    {
                        var prompts = reply["prompt ".Length..] == "1";
                        if (executable is not null)
                            ui.Post(_ => manager.SetHostPrompt(server, executable, prompts), null);
                    }
                    else if (reply.StartsWith("ready ", StringComparison.Ordinal))
                    {
                        var ready = reply["ready ".Length..] == "1";
                        if (executable is not null)
                            ui.Post(_ => manager.SetHostReady(server, executable, ready), null);
                    }
                    else if (reply.StartsWith("folder ", StringComparison.Ordinal))
                    {
                        var folder = reply["folder ".Length..];
                        if (executable is not null)
                            ui.Post(_ => manager.SetHostFolder(server, executable, folder), null);
                    }
                    else
                    {
                        Accept(reply, server);
                    }
                }
            }
            catch (IOException) { }
            finally
            {
                Listeners.TryRemove(server, out _);
                listener.Outbox.Writer.TryComplete();
                ui.Post(_ => manager.ForgetHost(server), null);
            }
            await pump.ConfigureAwait(false);
        }
    }

    static async Task Pump(NamedPipeServerStream server, Listener listener)
    {
        try
        {
            using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
            await foreach (var line in listener.Outbox.Reader.ReadAllAsync().ConfigureAwait(false))
                await writer.WriteLineAsync(line).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            Listeners.TryRemove(server, out _);
        }
    }

    static void Accept(string reply, NamedPipeServerStream server)
    {
        var separator = reply.IndexOf(' ');
        if (separator < 0 || !int.TryParse(reply[(separator + 1)..], out var id))
            return;
        var verb = reply[..separator];
        if (verb is not ("claim" or "accepted") || !Requests.TryRemove(id, out var request))
            return;
        if (verb == "claim")
            Send([server], $"go {id}");
        request.TrySetResult();
    }

    public static bool HasListeners => !Listeners.IsEmpty;

    public static bool HasListenerFrom(string executable) =>
        Listeners.Values.Any(listener =>
            string.Equals(listener.Executable, executable, StringComparison.OrdinalIgnoreCase)
        );

    public static async Task<bool> RequestNewWindow(string folder, string? executable)
    {
        if (Listeners.IsEmpty)
            return false;

        var id = Interlocked.Increment(ref lastRequest);
        var request = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Requests[id] = request;
        Send(Listeners.Keys, $"new-window {id} {folder}");
        if (await Accepted(request, OwnerTimeoutMilliseconds))
            return true;
        var sibling = Listeners
            .FirstOrDefault(entry =>
                executable is not null
                && string.Equals(
                    entry.Value.Executable,
                    executable,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            .Key;
        if (sibling is not null)
            Send([sibling], $"new-window-any {id}");
        if (await Accepted(request, NewWindowTimeoutMilliseconds - OwnerTimeoutMilliseconds))
            return true;
        return !Requests.TryRemove(id, out _);
    }

    static async Task<bool> Accepted(TaskCompletionSource request, int milliseconds)
    {
        try
        {
            await request.Task.WaitAsync(TimeSpan.FromMilliseconds(milliseconds));
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    static void Send(IEnumerable<NamedPipeServerStream> servers, string line)
    {
        foreach (var server in servers)
        {
            if (Listeners.TryGetValue(server, out var listener))
                listener.Outbox.Writer.TryWrite(line);
        }
    }

    static void Run(string line, string? executable, TabManager manager)
    {
        switch (line)
        {
            case "next":
                manager.Cycle(1);
                break;
            case "previous":
                manager.Cycle(-1);
                break;
            case "handover":
                manager.HandOver();
                break;
            case "theme":
                manager.ThemeChanged();
                break;
            case "uninstalled" when executable is not null:
                manager.Uninstalled(executable);
                break;
        }
    }

    public static bool Send(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                Name,
                PipeDirection.Out,
                PipeOptions.CurrentUserOnly
            );
            client.Connect(1000);
            using var writer = new StreamWriter(client);
            writer.WriteLine(command);
            return true;
        }
        catch (Exception exception)
            when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
