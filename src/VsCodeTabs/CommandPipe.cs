using System.Collections.Concurrent;
using System.IO.Pipes;

namespace VsCodeTabs;

internal static class CommandPipe
{
    const int OwnerTimeoutMilliseconds = 250;
    const int NewWindowTimeoutMilliseconds = 1000;

    sealed record Listener(StreamWriter Writer, string? Executable);

    static readonly string Name = $"vscode-tabs-{Environment.UserName}";
    static readonly ConcurrentDictionary<NamedPipeServerStream, Listener> Listeners = new();
    static readonly ConcurrentDictionary<int, TaskCompletionSource> Requests = new();
    static int lastRequest;

    public static async Task Listen(TabManager manager)
    {
        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Listen must start on the UI thread.");
        while (true)
        {
            var server = new NamedPipeServerStream(Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await server.WaitForConnectionAsync().ConfigureAwait(false);
            _ = Serve(server, manager, ui);
        }
    }

    static async Task Serve(NamedPipeServerStream server, TabManager manager, SynchronizationContext ui)
    {
        using (server)
        using (var reader = new StreamReader(server, leaveOpen: true))
        {
            var line = await reader.ReadLineAsync().ConfigureAwait(false) ?? "";
            if (line != "listen")
            {
                ui.Post(_ => Run(line, manager), null);
                return;
            }

            var executable = Native.GetNamedPipeClientProcessId(server.SafePipeHandle, out var processId)
                ? Win.ProcessPathOf(processId)
                : null;
            Listeners[server] = new Listener(new StreamWriter(server, leaveOpen: true) { AutoFlush = true }, executable);
            try
            {
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { } reply)
                {
                    if (reply.StartsWith("theme ", StringComparison.Ordinal))
                    {
                        var hints = ThemeHints.Parse(reply["theme ".Length..]);
                        if (executable is not null)
                            ui.Post(_ => manager.SetThemeHints(executable, hints), null);
                    }
                    else
                    {
                        Accept(reply);
                    }
                }
            }
            catch (IOException)
            {
            }
            finally
            {
                Listeners.TryRemove(server, out _);
            }
        }
    }

    static void Accept(string reply)
    {
        const string prefix = "accepted ";
        if (reply.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(reply[prefix.Length..], out var id)
            && Requests.TryRemove(id, out var request))
            request.TrySetResult();
    }

    public static async Task<bool> RequestNewWindow(string folder, string? executable)
    {
        if (Listeners.IsEmpty)
            return false;

        var id = Interlocked.Increment(ref lastRequest);
        var request = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Requests[id] = request;
        try
        {
            Send(Listeners.Keys, $"new-window {id} {folder}");
            if (await Accepted(request, OwnerTimeoutMilliseconds))
                return true;
            var sibling = Listeners.FirstOrDefault(entry =>
                executable is not null && string.Equals(entry.Value.Executable, executable, StringComparison.OrdinalIgnoreCase)).Key;
            if (sibling is not null)
                Send([sibling], $"new-window-any {id}");
            return await Accepted(request, NewWindowTimeoutMilliseconds - OwnerTimeoutMilliseconds);
        }
        finally
        {
            Requests.TryRemove(id, out _);
        }
    }

    static async Task<bool> Accepted(TaskCompletionSource request, int milliseconds) =>
        await Task.WhenAny(request.Task, Task.Delay(milliseconds)) == request.Task;

    static void Send(IEnumerable<NamedPipeServerStream> servers, string line)
    {
        foreach (var server in servers)
        {
            if (!Listeners.TryGetValue(server, out var listener))
                continue;
            try
            {
                lock (listener.Writer)
                    listener.Writer.WriteLine(line);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                Listeners.TryRemove(server, out _);
            }
        }
    }

    static void Run(string line, TabManager manager)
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
        }
    }

    public static bool Send(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(1000);
            using var writer = new StreamWriter(client);
            writer.WriteLine(command);
            return true;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
