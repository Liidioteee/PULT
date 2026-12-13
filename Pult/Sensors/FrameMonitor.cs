using System.Diagnostics;
using System.Security.Cryptography;

namespace Pult;

readonly record struct FrameStats(double Fps, double Ms, double? Low, double Average,
    double? PointLow, double? P99, double Maximum, double SlowPercent);

sealed class FrameSeries
{
    readonly Dictionary<string, Queue<(long At, double Ms)>> samples = [];
    int pid = -1, chain, duration;

    public void Add(string line, long now, uint target)
    {
        var fields = line.Split(',');
        if (fields[0] == "Application")
        {
            pid = Array.IndexOf(fields, "ProcessID");
            chain = Array.IndexOf(fields, "SwapChainAddress");
            duration = Array.FindIndex(fields, f => f.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase));
            return;
        }
        if (pid < 0 || chain < 0 || duration < 0 || fields.Length <= Math.Max(pid, Math.Max(chain, duration)) ||
            !uint.TryParse(fields[pid], out var process) || process != target ||
            !double.TryParse(fields[duration], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ||
            !(ms > 0 && ms < 30000)) return;
        var key = fields[chain];
        if (!samples.TryGetValue(key, out var list)) samples[key] = list = new();
        list.Enqueue((now, ms));
        while (list.Count > 8192 || list.Peek().At < now - 30000) list.Dequeue();
    }

    public FrameStats? Read(long now)
    {
        foreach (var key in samples.Where(p => p.Value.Last().At < now - 5000).Select(p => p.Key).ToList())
            samples.Remove(key);
        var main = samples.Values.MaxBy(q => q.Count(f => f.At >= now - 1500));
        if (main == null) return null;
        var recent = main.Where(f => f.At >= now - 1500).ToArray();
        if (recent.Length < 2) return null;
        double mean = recent.Average(f => f.Ms);
        var window = main.Where(f => f.At >= now - 5000).Select(f => f.Ms).Order().ToArray();
        var longWindow = main.Where(f => f.At >= now - 30000).Select(f => f.Ms).ToArray();
        int count = window.Length;
        double? low = count >= 100 ? 1000 / window.TakeLast((count + 99) / 100).Average() : null;
        double? pointLow = longWindow.Length >= 1000
            ? 1000 / longWindow.OrderDescending().Take((longWindow.Length + 999) / 1000).Average() : null;
        return new(1000 / mean, mean, low, 1000 / window.Average(), pointLow,
            count >= 100 ? window[(int)Math.Ceiling(count * .99) - 1] : null, window[^1],
            100d * window.Count(ms => ms > 33.3) / count);
    }
}

sealed class FrameMonitor : IDisposable
{
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    static readonly string Exe = Path.Combine(AppContext.BaseDirectory, "Vendor", "PresentMon.exe");
    const string Digest = "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
    readonly string session = "Pult_" + Guid.NewGuid().ToString("N");
    Process? process;
    FrameSeries series = new();
    uint current;
    bool blocked;
    volatile bool deniedMessage;
    public bool AccessDenied { get; private set; }
    internal static bool IsAccessError(string? line) =>
        line?.Contains("failed to start trace session: access denied", StringComparison.OrdinalIgnoreCase) == true;
    public string Status { get; private set; } = "Ожидание запуска оверлея";
    static ProcessStartInfo Command(string args) => new(Exe, args)
    {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        WorkingDirectory = Path.GetDirectoryName(Exe)!
    };
    public static bool Installed() => File.Exists(Exe) &&
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Exe))) == Digest;

    public FrameStats? Update(bool enabled, uint editor = 0)
    {
        if (!enabled)
        {
            Stop(); blocked = false; AccessDenied = false;
            Status = "Запустите оверлей и откройте игру";
            return null;
        }
        if (blocked) return null;
        if (process?.HasExited == true) return Exited();
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid == Environment.ProcessId || pid == editor || pid == 0)
        {
            Stop(); Status = "Переключитесь в окно игры";
            return null;
        }
        if (current != pid) Stop();
        if (process == null)
        {
            try
            {
                if (!Installed()) throw new IOException();
                current = pid;
                var buffer = series = new();
                var args = $"--session_name {session} --process_id {pid} --output_stdout --v1_metrics " +
                           "--no_console_stats --no_track_display --no_track_gpu --no_track_input --terminate_on_proc_exit";
                process = Process.Start(Command(args))!;
                deniedMessage = false;
                process.ErrorDataReceived += (_, e) =>
                {
                    if (IsAccessError(e.Data)) deniedMessage = true;
                };
                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data is { } line)
                        lock (buffer) buffer.Add(line, Environment.TickCount64, pid);
                };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Status = "Проверьте файл Vendor\\PresentMon.exe";
                blocked = true; Stop(); return null;
            }
        }
        if (process.HasExited) return Exited();
        lock (series)
        {
            var values = series.Read(Environment.TickCount64);
            Status = values == null ? $"Ожидание кадров · PID {pid}" : $"PresentMon · PID {pid}";
            return values;
        }
    }

    FrameStats? Exited()
    {
        // Drain redirected output before deciding whether Windows needs to prompt.
        process!.WaitForExit();
        int code = process.ExitCode;
        blocked = code != 0;
        AccessDenied = code == 6 && deniedMessage;
        Status = code switch
        {
            0 => "Ожидание окна",
            _ when AccessDenied => "Windows ограничила доступ к FPS (ETW)",
            _ => $"Ошибка PresentMon ({code}). Перезапустите оверлей."
        };
        Stop();
        return null;
    }

    void Stop()
    {
        if (process == null) return;
        try
        {
            if (!process.HasExited)
            {
                if (Installed())
                {
                    using var stop = Process.Start(Command($"--session_name {session} --terminate_existing_session"));
                    stop?.WaitForExit(1300);
                }
                if (!process.WaitForExit(600)) process.Kill();
            }
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or UnauthorizedAccessException) { }
        finally { process.Dispose(); process = null; current = 0; }
    }

    public void Dispose() => Stop();
}
