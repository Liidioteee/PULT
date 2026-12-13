using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace Pult;

// A declined UAC prompt must not reappear on a timer tick, profile change or Alt+Tab.
sealed class FramePermission
{
    public bool Attempted { get; private set; }

    public bool TryBegin(Preferences prefs, bool running, bool denied, bool retry)
    {
        if (!running || !denied || !prefs.Current.Widgets.Any(w => w.Visible && w.Info.Frames))
            return false;
        if (!retry && (Attempted || !prefs.AutoRequestFps)) return false;
        Attempted = true;
        return true;
    }
}

// The optional worker only samples the foreground process. It accepts a single
// on/off byte, never paths, process IDs, launch arguments or user profiles.
sealed class FrameAccess : IDisposable
{
    readonly FrameMonitor local = new();
    NamedPipeServerStream? worker;
    public string Status { get; private set; } = "Ожидание запуска оверлея";
    public bool Connected => worker?.IsConnected == true;
    public bool AccessDenied => !Connected && local.AccessDenied;
    static string Name(Guid id) => "Pult.Frames." + id.ToString("N");
    internal record Sample(string Status, double? Fps, double? Ms, double? Low);

    public async Task<string> Request()
    {
        if (Connected) return "Доступ уже запрошен";
        var id = Guid.NewGuid();
        NamedPipeServerStream? pipe = null;
        try
        {
            if (!FrameMonitor.Installed()) return "Проверьте файл Vendor\\PresentMon.exe";
            pipe = new NamedPipeServerStream(Name(id), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory,
                Arguments = $"--frame-worker {id:N} {Environment.ProcessId}"
            };
            using var child = await Task.Run(() => Process.Start(start));
            using var timeout = new CancellationTokenSource(10000);
            await pipe.WaitForConnectionAsync(timeout.Token);
            worker = pipe;
            return "Модуль FPS подключён до закрытия PULT";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Запрос отменён"; }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or OperationCanceledException)
        { return "Не удалось подключить модуль FPS"; }
        finally { if (worker != pipe) pipe?.Dispose(); }
    }

    public (double Fps, double Ms, double? Low)? Update(bool enabled)
    {
        if (worker == null)
        {
            var data = local.Update(enabled);
            Status = local.Status;
            return data;
        }
        local.Update(false);
        try
        {
            var sample = Exchange(worker, enabled).GetAwaiter().GetResult();
            Status = "Модуль FPS подключён · " + sample.Status;
            if (sample.Fps is double fps && sample.Ms is double ms) return (fps,ms,sample.Low);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            worker.Dispose(); worker = null; Status = "Модуль FPS отключён";
        }
        return null;
    }

    internal static async Task<Sample> Exchange(Stream pipe, bool enabled)
    {
        using var timeout = new CancellationTokenSource(6000);
        await pipe.WriteAsync(new byte[]{ enabled ? (byte)1 : (byte)0 }, timeout.Token).ConfigureAwait(false);
        byte[] header = new byte[4];
        await pipe.ReadExactlyAsync(header,timeout.Token).ConfigureAwait(false);
        var length = BitConverter.ToInt32(header);
        if (length is <= 0 or > 2048) throw new IOException();
        var data = new byte[length];
        await pipe.ReadExactlyAsync(data,timeout.Token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<Sample>(data) ?? throw new IOException();
    }

    [DllImport("kernel32", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);

    public static void Serve(Guid id, uint editor)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".",Name(id),PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Anonymous);
            pipe.Connect(5000);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid) || pid != editor) return;
            using var frames = new FrameMonitor();
            while (true)
            {
                int request = pipe.ReadByte();
                if (request is not (0 or 1)) break;
                var data = frames.Update(request != 0, editor);
                var sample = new Sample(frames.Status,data?.Fps,data?.Ms,data?.Low);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(sample);
                pipe.Write(BitConverter.GetBytes(bytes.Length));
                pipe.Write(bytes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException) { }
    }

    public void Dispose()
    {
        worker?.Dispose(); local.Dispose();
    }
}
