using System.Diagnostics;
using System.IO;
using System.Text;

namespace WorkspaceHost;

/// <summary>Owns only the monitor process launched by this host.</summary>
internal sealed class RoostWatchController : IDisposable
{
    private Process? process;
    private EventWaitHandle? stopEvent;
    private readonly object gate = new();

    public bool IsRunning
    {
        get
        {
            lock (gate)
                return process is { HasExited: false };
        }
    }
    public event Action? StateChanged;
    public event Action<string>? OutputLine;
    internal int? ProcessId
    {
        get
        {
            lock (gate)
                return IsRunning ? process!.Id : null;
        }
    }

    public void Start(string executable, bool hidden = false, string? image = null, bool captureOutput = false)
    {
        lock (gate)
            StartCore(executable, hidden, image, captureOutput);
    }

    private void StartCore(string executable, bool hidden, string? image, bool captureOutput)
    {
        if (IsRunning)
            return;
        CleanUp();
        if (!File.Exists(executable))
            throw new FileNotFoundException("Roost monitor is unavailable. Rebuild using launch-workspace.cmd.", executable);

        string eventName = "Local\\StallworthRoostWatch-" + Guid.NewGuid().ToString("N");
        stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = !hidden && !captureOutput,
            CreateNoWindow = hidden || captureOutput,
            RedirectStandardOutput = captureOutput,
            RedirectStandardError = captureOutput,
            WorkingDirectory = Path.GetDirectoryName(executable)!
        };
        if (captureOutput)
        {
            start.StandardOutputEncoding = Encoding.UTF8;
            start.StandardErrorEncoding = Encoding.UTF8;
        }
        start.ArgumentList.Add("--watch");
        start.ArgumentList.Add("--stop-event");
        start.ArgumentList.Add(eventName);
        if (image != null)
        {
            start.ArgumentList.Add("--image");
            start.ArgumentList.Add(image);
        }

        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("Roost monitor did not start.");
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => StateChanged?.Invoke();
            if (captureOutput)
            {
                process.OutputDataReceived += (_, e) => { if (e.Data != null) OutputLine?.Invoke(e.Data); };
                process.ErrorDataReceived += (_, e) => { if (e.Data != null) OutputLine?.Invoke(e.Data); };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            StateChanged?.Invoke();
        }
        catch
        {
            CleanUp();
            throw;
        }
    }

    public Task StopAsync() => Task.Run(Stop);

    private void CleanUp()
    {
        process?.Dispose();
        process = null;
        stopEvent?.Dispose();
        stopEvent = null;
    }

    private void Stop()
    {
        lock (gate)
        {
            if (IsRunning)
            {
                stopEvent?.Set();
                if (!process!.WaitForExit(2000) && !process.HasExited)
                    process.Kill(entireProcessTree: false);
            }
            CleanUp();
        }
        StateChanged?.Invoke();
    }

    public void Dispose() => Stop();
}
