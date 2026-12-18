using System.Text.Json;
using System.Text.Json.Serialization;
using Roost.Interop;
using System.Diagnostics;

try
{
    var config = RoostBackend.DefaultConfiguration();
    if (args.Length == 1 && args[0] == "--self-test")
    {
        config.ImageName = Process.GetCurrentProcess().ProcessName + ".exe";
        var client = new RoostBackend(config);
        using (client)
        {
            var first = client.Poll();
            var own = first.Processes.Single(p => p.Identity.Pid == Environment.ProcessId);
            if (own.PrivateCommitBytes is not > 0 || own.WorkingSetBytes is not > 0 || own.Identity.CreatedFileTime == 0)
                throw new Exception("Managed interop did not return valid self-process metrics.");
            if (own.PrivateWorkingSetBytes is { } privateBytes && privateBytes + own.SharedWorkingSetBytes != own.WorkingSetBytes)
                throw new Exception("Managed memory fields do not agree.");
            if (client.PlanLaunch().ObservedInstances != first.Processes.Count)
                throw new Exception("Managed launch decision count does not match the native snapshot.");
            Thread.Sleep(30);
            if (!client.Poll().Processes.Any(p => p.Identity.Pid == Environment.ProcessId && p.CpuPercentOneCore != null))
                throw new Exception("CPU delta was not returned through managed interop.");
        }
        try
        {
            client.Poll();
            throw new Exception("Disposed backend still accepts calls.");
        }
        catch (ObjectDisposedException)
        {
        }
        Console.WriteLine("PASS: C# ABI sizes, UTF-16 strings/struct marshalling, native self-process metrics, CPU delta, launch-plan counts, SafeHandle disposal. No instance control operations executed.");
        return 0;
    }
    if (args.Length == 2 && args[0] == "--image")
        config.ImageName = args[1];
    else if (args.Length != 0)
    {
        Console.Error.WriteLine("Usage: Roost.Probe [--image HD-Player.exe]");
        return 2;
    }

    using var backend = new RoostBackend(config);
    var snapshot = backend.Poll();
    var json = new JsonSerializerOptions { WriteIndented = true, IncludeFields = true };
    json.Converters.Add(new JsonStringEnumConverter());
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        snapshot,
        launch = backend.PlanLaunch()
    }, json));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
