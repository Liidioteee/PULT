using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Pult;

readonly record struct Reading(double? Number, string? Text = null)
{
    public string Format(int precision) => Text ??
        (Number is double n && double.IsFinite(n) ? n.ToString("F" + precision, CultureInfo.InvariantCulture) : "—");
    public static Reading FromJson(JsonElement root, string path)
    {
        foreach (var part in path.Split('.'))
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(part, out root)) return default;
        if (root.ValueKind == JsonValueKind.Number && root.TryGetDouble(out double n) && double.IsFinite(n)) return new(n);
        if (root.ValueKind is JsonValueKind.String or JsonValueKind.False or JsonValueKind.True)
        {
            var text = root.ToString().ReplaceLineEndings(" ");
            return new(null, text[..Math.Min(text.Length, 160)]);
        }
        return default;
    }
}

sealed class Sampler : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Memory
    {
        public uint Size, Load;
        public ulong Total, Available, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory data);
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    readonly Nvidia nvidia = new();
    public readonly FrameAccess Frames = new();
    readonly Dictionary<string, Counter> counters = [];
    readonly Dictionary<string, (long Received, long Sent)> traffic = [];
    readonly Dictionary<string, (long Start, Task<Reading> Task, Reading Value)> pings = [];
    long idle, cpu, previous;
    public long Started = Environment.TickCount64;
    public string FrameStatus => Frames.Status;
    static string Duration(long ms)
    {
        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";
    }

    public Dictionary<string, Reading> Sample(Widget[] widgets, bool running, bool dashboard)
    {
        var now = DateTime.Now;
        var tick = Environment.TickCount64;
        var values = new Dictionary<string, Reading>
        {
            ["Clock"] = new(null, now.ToString("HH:mm")),
            ["Date"] = new(null, now.ToString("dd.MM.yyyy")),
            ["Session"] = new(null, Duration(tick - Interlocked.Read(ref Started))),
            ["Uptime"] = new(null, Duration(tick))
        };
        bool Needs(Source s) => dashboard || widgets.Any(w => w.Source == s);
        if (GetSystemTimes(out long i, out long k, out long u))
        {
            var total = k + u;
            if (cpu > 0 && total > cpu) values["Cpu"] = new(Math.Clamp(100d * (1 - (i - idle) / (double)(total - cpu)), 0, 100));
            (cpu, idle) = (total, i);
        }
        var mem = new Memory { Size = (uint)Marshal.SizeOf<Memory>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            values["MemoryPercent"] = new(mem.Load);
            values["Memory"] = new((mem.Total - mem.Available) / 1073741824d);
        }
        if (Needs(Source.Battery))
        {
            var power = Forms.SystemInformation.PowerStatus;
            if (power.BatteryLifePercent is >= 0 and <= 1 && !power.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery))
                values["Battery"] = new(power.BatteryLifePercent * 100);
        }

        if (Frames.Update(running && widgets.Any(w => w.Info.Frames)) is { } fps)
        {
            values["Fps"] = new(fps.Fps); values["FrameTime"] = new(fps.Ms); values["Low"] = new(fps.Low);
        }
        HashSet<string> requested = [];
        Dictionary<string, double> Collect(string path)
        {
            requested.Add(path);
            if (!counters.TryGetValue(path, out var c)) counters[path] = c = new(path);
            return c.Collect();
        }
        if (Needs(Source.Gpu) || Needs(Source.Power) || Needs(Source.Temperature) || Needs(Source.Vram))
        {
            nvidia.Read(values);
            if (Needs(Source.Gpu) && !values.ContainsKey("Gpu"))
            {
                var engines = Collect(@"\GPU Engine(*)\Utilization Percentage");
                var load = engines.GroupBy(p => p.Key[Math.Max(0, p.Key.IndexOf("_luid_", StringComparison.Ordinal))..])
                    .Select(g => (double?)g.Sum(p => p.Value)).Max();
                if (load.HasValue) values["Gpu"] = new(Math.Clamp(load.Value, 0, 100));
            }
            if (Needs(Source.Vram) && !values.ContainsKey("Vram"))
            {
                var vram = Collect(@"\GPU Adapter Memory(*)\Dedicated Usage");
                if (vram.Count != 0) values["Vram"] = new(vram.Values.Sum() / 1073741824d);
            }
        }
        foreach (var w in widgets.Where(w => w.Source == Source.Counter).DistinctBy(w => w.Key))
        {
            var data = Collect(w.Input);
            if (data.Count > 0) values[w.Key] = new(data.Values.Sum());
        }
        foreach (var key in counters.Keys.Except(requested).ToArray())
        {
            counters[key].Dispose(); counters.Remove(key);
        }
        foreach (var w in widgets.Where(w => w.Source == Source.Text)) values[w.Key] = new(null, w.Input);
        if (widgets.Any(w => w.Source == Source.Json))
        {
            try
            {
                using var json = JsonDocument.Parse(Store.Read(Store.Data, 1024 * 1024));
                foreach (var w in widgets.Where(w => w.Source == Source.Json))
                    values[w.Key] = Reading.FromJson(json.RootElement, w.Input);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
        }
        var hosts = widgets.Where(w => w.Source == Source.Ping).Select(w => w.Input.Trim()).Distinct().ToList();
        if (dashboard && !hosts.Contains("")) hosts.Add("");
        foreach (var key in pings.Keys.Except(hosts).ToArray()) pings.Remove(key);
        if (Needs(Source.Download) || Needs(Source.Upload) || hosts.Count > 0)
            Network(values, tick, hosts);
        else previous = 0;
        return values;
    }

    void Network(Dictionary<string, Reading> values, long tick, List<string> hosts)
    {
        IPAddress? gateway = null;
        long download = 0, upload = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                         n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var stats = nic.GetIPStatistics();
                var (rx, tx) = (stats.BytesReceived, stats.BytesSent);
                if (traffic.TryGetValue(nic.Id, out var last))
                {
                    download += Math.Max(0, rx - last.Received); upload += Math.Max(0, tx - last.Sent);
                }
                traffic[nic.Id] = (rx, tx);
                gateway ??= nic.GetIPProperties().GatewayAddresses.Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            }
            if (previous != 0 && tick > previous)
            {
                values["Download"] = new(download / (tick - previous) / 1000d);
                values["Upload"] = new(upload / (tick - previous) / 1000d);
            }
            previous = tick;
        }
        catch (NetworkInformationException) { previous = 0; }

        foreach (var host in hosts)
        {
            var target = host.Length == 0 ? gateway?.ToString() : host;
            if (string.IsNullOrEmpty(target)) continue;
            if (!pings.TryGetValue(host, out var p)) p = (tick, Measure(target), default);
            else if (p.Task.IsCompleted)
            {
                p.Value = p.Task.IsCompletedSuccessfully ? p.Task.Result : default;
                if (tick - p.Start >= 1000) p = (tick, Measure(target), p.Value);
            }
            pings[host] = p;
            values["Ping:" + host] = p.Value;
        }
    }

    static async Task<Reading> Measure(string address)
    {
        try
        {
            using var ping = new Ping();
            var response = await ping.SendPingAsync(address, 950).ConfigureAwait(false);
            if (response.Status == IPStatus.Success) return new(response.RoundtripTime);
        }
        catch (Exception e) when (e is PingException or ArgumentException or SocketException or InvalidOperationException) { }
        return default;
    }
    public void Dispose()
    {
        Frames.Dispose();
        nvidia.Dispose();
        foreach (var c in counters.Values) c.Dispose();
    }
}
