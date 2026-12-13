using System.ComponentModel;
using System.Diagnostics;

namespace Pult;

sealed class ForegroundMetrics
{
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    int lastId;
    long lastTime;
    double lastCpu;

    public void Read(Dictionary<string, Reading> values, Func<Source,bool> needs)
    {
        if (!needs(Source.AppCpu) && !needs(Source.AppRam) && !needs(Source.AppThreads))
        {
            lastId = 0;
            return;
        }
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        if (id == 0 || id == Environment.ProcessId) { lastId = 0; return; }
        try
        {
            using var app = Process.GetProcessById(id);
            if (needs(Source.AppRam)) values["AppRam"] = new(app.WorkingSet64 / 1073741824d);
            if (needs(Source.AppThreads)) values["AppThreads"] = new(app.Threads.Count);
            if (!needs(Source.AppCpu)) { lastId = 0; return; }
            var milliseconds = app.TotalProcessorTime.TotalMilliseconds;
            var now = Environment.TickCount64;
            if (id == lastId && now > lastTime && milliseconds >= lastCpu)
            {
                double percent = 100 * (milliseconds - lastCpu) / (now - lastTime) / Environment.ProcessorCount;
                values["AppCpu"] = new(Math.Clamp(percent,0,100));
            }
            (lastId,lastTime,lastCpu) = (id,now,milliseconds);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            lastId = 0; // The process may exit or deny access between samples.
        }
    }
}

static class SystemMetrics
{
    static readonly (Source Id, string Path, double Factor)[] Paths =
    [
        (Source.CpuClock, @"\Processor Information(_Total)\Processor Frequency", 1),
        (Source.CpuKernel, @"\Processor(_Total)\% Privileged Time", 1),
        (Source.CpuQueue, @"\System\Processor Queue Length", 1),
        (Source.Processes, @"\System\Processes", 1),
        (Source.Threads, @"\System\Threads", 1),
        (Source.CommitSize, @"\Memory\Committed Bytes", 1 / 1073741824d),
        (Source.CommitPercent, @"\Memory\% Committed Bytes In Use", 1),
        (Source.PagesIn, @"\Memory\Pages Input/sec", 1),
        (Source.DiskRead, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", 1e-6),
        (Source.DiskWrite, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", 1e-6),
        (Source.DiskReads, @"\PhysicalDisk(_Total)\Disk Reads/sec", 1),
        (Source.DiskWrites, @"\PhysicalDisk(_Total)\Disk Writes/sec", 1),
        (Source.DiskLatency, @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer", 1000)
    ];

    public static void Read(Dictionary<string, Reading> values, Func<Source,bool> needs,
                            Func<string, Dictionary<string,double>> collect)
    {
        foreach (var (id,path,factor) in Paths)
        {
            if (!needs(id)) continue;
            var data = collect(path);
            if (data.Count == 1) values[id.ToString()] = new(data.Values.First() * factor);
        }
        if (needs(Source.CpuPeak) || needs(Source.CpuThread))
        {
            double? peak = null;
            foreach (var (key,usage) in collect(@"\Processor(*)\% Processor Time"))
            {
                if (!int.TryParse(key,out int index)) continue;
                var load = Math.Clamp(usage,0,100);
                values[$"CpuThread:{index}"] = new(load);
                peak = Math.Max(peak ?? 0,load);
            }
            values["CpuPeak"] = new(peak);
        }
        if (needs(Source.DiskFree))
        {
            try
            {
                var volume = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                values["DiskFree"] = new(volume.AvailableFreeSpace / 1073741824d);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

sealed class PingHistory
{
    readonly Queue<double?> results = new();
    public double? Latest { get; private set; }
    public double? Loss { get; private set; }
    public double? Jitter { get; private set; }

    public void Record(double? ms)
    {
        Latest = ms;
        results.Enqueue(ms);
        if (results.Count > 30) results.Dequeue();
        Loss = 100d * results.Count(x => !x.HasValue) / results.Count;
        var valid = results.OfType<double>().ToArray();
        Jitter = valid.Length < 2 ? null : valid.Zip(valid.Skip(1), (a,b) => Math.Abs(b - a)).Average();
    }
}
