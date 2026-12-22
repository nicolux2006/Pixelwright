using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Agent;

/// <summary>
/// Connection to the settings window. Exists only while the window is open or opening; the pipe
/// can be opened by the same user only.
/// </summary>
sealed class SettingsPipe(Action<PipeRequest> onRequest, Action onConnected, Action onDisconnected)
{
    readonly Lock _gate = new();
    NamedPipeServerStream? _pipe;
    string? _pending;
    bool _listening, _writing;

    public bool Connected { get { lock (_gate) return _pipe?.IsConnected == true; } }

    /// <summary>Waits for the window on a background thread.</summary>
    public void Listen()
    {
        lock (_gate)
        {
            if (_listening) return;
            _listening = true;
        }
        new Thread(Serve) { IsBackground = true }.Start();
    }

    void Serve()
    {
        try
        {
            using var pipe = new NamedPipeServerStream(PipeName.For(Process.GetCurrentProcess().SessionId), PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            lock (_gate) _pipe = pipe;
            pipe.WaitForConnection();
            onConnected();
            using var reader = new StreamReader(pipe, leaveOpen: true);
            while (reader.ReadLine() is { } line)
            {
                try { if (JsonSerializer.Deserialize(line, PipeJson.Default.PipeRequest) is { } request) onRequest(request); }
                catch (JsonException e) { Log.Write($"settings window sent something unreadable: {e.Message}"); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException) { Log.Write($"settings pipe: {e.Message}"); }
        finally
        {
            lock (_gate) (_pipe, _pending, _writing, _listening) = (null, null, false, false);
            onDisconnected();
        }
    }

    /// <summary>Never blocks; if the window is slow it only gets the newest state.</summary>
    public void Send(PipeState state)
    {
        var line = JsonSerializer.Serialize(state, PipeJson.Default.PipeState) + "\n";
        lock (_gate)
        {
            if (_pipe is not { IsConnected: true } pipe) return;
            _pending = line;
            if (_writing) return;
            _writing = true;
            _ = Task.Run(() => WriteAsync(pipe));
        }
    }

    async Task WriteAsync(NamedPipeServerStream pipe)
    {
        while (true)
        {
            string line;
            lock (_gate)
            {
                if (_pipe != pipe) return;
                if (_pending is null) { _writing = false; return; }
                (line, _pending) = (_pending, null);
            }
            try { await pipe.WriteAsync(System.Text.Encoding.UTF8.GetBytes(line)); }
            // The reading side notices the end and cleans up.
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { return; }
        }
    }
}
