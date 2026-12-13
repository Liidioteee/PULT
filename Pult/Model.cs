using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pult;

enum Meter { Value, Graph, Bar, Ring }
enum Source
{
    Fps, FrameTime, Low, Cpu, Gpu, Temperature, Vram, Power, Memory, MemoryPercent,
    Download, Upload, Ping, Battery, Clock, Date, Session, Uptime, Text, Json, Counter
}

record Sensor(Source Id, string Name, string Label, string Unit, string Icon, string Color,
              double Max = 100, int Precision = 0, double Sample = 50)
{
    public const string Lime = "#C0F65A", Blue = "#6EB5FF", Lilac = "#BC94FF",
        Orange = "#FFAF68", Mint = "#59DFCF", Pink = "#FB7892", Snow = "#F5F7FA";
    public static readonly Sensor[] All =
    [
        new(Source.Fps, "Частота кадров", "FPS", "", "pulse", Lime, 240, 0, 144),
        new(Source.FrameTime, "Время кадра", "FT", "мс", "timer", Lime, 35, 1, 6.9),
        new(Source.Low, "1% Low", "1% LOW", "", "chart", Lime, 240, 0, 112),
        new(Source.Cpu, "Процессор", "CPU", "%", "chip", Blue, Sample: 42),
        new(Source.Gpu, "Видеокарта", "GPU", "%", "gpu", Lilac, Sample: 86),
        new(Source.Temperature, "Температура GPU", "GPU", "°C", "heat", Orange, Sample: 65),
        new(Source.Vram, "Видеопамять", "VRAM", "ГБ", "memory", Pink, 16, 1, 6.8),
        new(Source.Power, "Мощность GPU", "GPU", "Вт", "power", Orange, 450, 0, 178),
        new(Source.Memory, "Оперативная память", "RAM", "ГБ", "memory", Orange, 32, 1, 12.4),
        new(Source.MemoryPercent, "Загрузка памяти", "RAM", "%", "memory", Orange, Sample: 57),
        new(Source.Download, "Скорость загрузки", "↓", "МБ/с", "down", Mint, 25, 1, 3.2),
        new(Source.Upload, "Скорость отдачи", "↑", "МБ/с", "up", Mint, 25, 1, 1.5),
        new(Source.Ping, "Пинг", "PING", "мс", "signal", Mint, 150, 0, 24),
        new(Source.Battery, "Заряд батареи", "BAT", "%", "battery", Lime, Sample: 94),
        new(Source.Clock, "Часы", "", "", "clock", Snow),
        new(Source.Date, "Дата", "", "", "calendar", Snow),
        new(Source.Session, "Время сессии", "", "", "timer", Snow),
        new(Source.Uptime, "Время работы ПК", "", "", "timer", Snow),
        new(Source.Text, "Свой текст", "", "", "text", Snow),
        new(Source.Json, "Значение из JSON", "DATA", "", "braces", Mint, 100, 1),
        new(Source.Counter, "Счётчик Windows", "PDH", "", "chart", Blue, 100, 1)
    ];
    public bool IsText => Id is Source.Text or Source.Clock or Source.Date or Source.Uptime or Source.Session;
    public bool Frames => Id is Source.Fps or Source.FrameTime or Source.Low;
    public static Sensor Get(Source id) => All[(int)id];
}

sealed class Widget
{
    public Source Source { get; set; }
    public Meter Meter { get; set; }
    public string Label { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Input { get; set; } = "";
    public bool Visible { get; set; } = true;
    public bool Icon { get; set; } = true;
    public bool Bold { get; set; } = true;
    public string Font { get; set; } = "Segoe UI";
    public int FontSize { get; set; } = 38;
    public string Accent { get; set; } = Sensor.Lime;
    public string Foreground { get; set; } = Sensor.Snow;
    public string Background { get; set; } = "#0C1017";
    public int Alpha { get; set; } = 81;
    public int Radius { get; set; } = 16;
    public int Opacity { get; set; } = 100;
    public double Max { get; set; } = 100;
    public int Precision { get; set; }
    public bool Alert { get; set; }
    public bool Below { get; set; }
    public double Threshold { get; set; } = 90;
    public string AlertColor { get; set; } = "#FF586A";
    // Coordinates are fractions of the available space. This keeps edge alignment on other screens.
    public double X { get; set; }
    public double Y { get; set; }
    public int Width { get; set; } = 420;
    public int Height { get; set; } = 84;
    [JsonIgnore] public Sensor Info => Sensor.Get(Source);
    [JsonIgnore] public string Key => Source is Source.Json or Source.Counter or Source.Text or Source.Ping
        ? $"{Source}:{(Source == Source.Ping ? Input.Trim() : Input)}" : Source.ToString();
    public Widget Clone() => (Widget)MemberwiseClone();
    public void SetSource(Source id)
    {
        Source = id;
        Label = Info.Label;
        Unit = Info.Unit;
        Accent = Info.Color;
        Max = Info.Max;
        Precision = Info.Precision;
        Input = id switch
        {
            Source.Text => "Мой текст",
            Source.Json => "game.score",
            Source.Counter => @"\Processor(_Total)\% Processor Time",
            _ => ""
        };
        if (Info.IsText) Meter = Meter.Value;
    }
    public static Widget Create(Source source, Meter meter = Meter.Value)
    {
        var w = new Widget { Meter = meter };
        w.SetSource(source);
        return w;
    }
    public Rect Bounds(double span)
    {
        var width = Math.Min(Width, span);
        return new Rect(Math.Round(X * (span - width)), Math.Round(Y * (1080 - Height)), width, Height);
    }
    public void Move(double x, double y, double span, bool snap = false)
    {
        if (snap) { x = Math.Round(x / 12) * 12; y = Math.Round(y / 12) * 12; }
        X = Math.Clamp(x / Math.Max(1, span - Width), 0, 1);
        Y = Math.Clamp(y / (1080 - Height), 0, 1);
    }
    public static bool IsColor(string? s) => s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);
    public void Validate()
    {
        if (!Enum.IsDefined(Source) || !Enum.IsDefined(Meter) ||
            !new[]{ Accent, Foreground, Background, AlertColor }.All(IsColor) ||
            Label is not { Length: <= 48 } || Unit is not { Length: <= 24 } || Input is not { Length: <= 512 } ||
            Font is not { Length: > 0 and <= 100 } || Font.IndexOfAny(['/', '\\', ':', '#', ',']) >= 0)
            throw new InvalidDataException("Проверьте параметры виджета.");
        Width = Math.Clamp(Width, 80, 1920);
        Height = Math.Clamp(Height, 30, 600);
        X = Math.Clamp(X, 0, 1); Y = Math.Clamp(Y, 0, 1);
        Alpha = Math.Clamp(Alpha, 0, 100); Opacity = Math.Clamp(Opacity, 5, 100);
        Radius = Math.Clamp(Radius, 0, 150); FontSize = Math.Clamp(FontSize, 10, 250);
        Precision = Math.Clamp(Precision, 0, 5);
        Max = Math.Clamp(Max, .001, 1e15);
        if (!double.IsFinite(Threshold)) Threshold = 90;
    }
}

sealed class Profile
{
    public string Name { get; set; } = "Игровой";
    public List<Widget> Widgets { get; set; } = [];
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60 || Widgets is not { Count: <= 64 })
            throw new InvalidDataException("Проверьте профиль и число виджетов (до 64).");
        foreach (var w in Widgets)
        {
            if (w == null) throw new InvalidDataException();
            w.Validate();
        }
    }

    public static Profile Game()
    {
        var p = new Profile();
        void Add(Source id, Meter type, int x, int y, int width = 420, int height = 84)
        {
            var w = Widget.Create(id, type);
            w.Width = width; w.Height = height;
            w.Move(x, y, 1920);
            p.Widgets.Add(w);
        }
        Add(Source.Fps, Meter.Graph, 48, 48, 420, 100);
        Add(Source.Cpu, Meter.Bar, 48, 160);
        Add(Source.Gpu, Meter.Bar, 48, 256);
        Add(Source.Memory, Meter.Bar, 48, 352);
        Add(Source.Ping, Meter.Value, 48, 948, 276);
        Add(Source.Clock, Meter.Value, 1656, 48, 216);
        return p;
    }
    public static Profile Small()
    {
        var p = new Profile { Name = "Минимализм" };
        foreach (var id in new[] { Source.Fps, Source.Cpu, Source.Gpu })
        {
            var w = Widget.Create(id);
            w.Icon = false; w.Width = 168; w.Height = 64; w.Alpha = 55; w.FontSize = 32;
            w.Move(24 + p.Widgets.Count * 180, 24, 1920);
            p.Widgets.Add(w);
        }
        return p;
    }
}

sealed class Preferences
{
    public List<Profile> Profiles { get; set; } = [Profile.Game(), Profile.Small()];
    public int Active { get; set; }
    public int Interval { get; set; } = 1000;
    public string Monitor { get; set; } = "";
    public int ToggleKey { get; set; } = 10;
    public int EditorKey { get; set; } = 11;
    public bool Snap { get; set; } = true;
    public bool Grid { get; set; }
    public bool HideEditor { get; set; } = true;
    public bool AutoRequestFps { get; set; } = true;
    public bool MinimizeOnClose { get; set; }
    public int Background { get; set; }
    [JsonIgnore] public Profile Current => Profiles[Active];
    public void Validate()
    {
        if (Profiles is not {Count: > 0 and <= 64} || Profiles.Any(x => x == null)) throw new InvalidDataException();
        foreach (var profile in Profiles) profile.Validate();
        Active = Math.Clamp(Active, 0, Profiles.Count - 1);
        if (!new[]{250,500,1000,2000,5000}.Contains(Interval)) Interval = 1000;
        ToggleKey = Math.Clamp(ToggleKey, 1, 12); EditorKey = Math.Clamp(EditorKey, 1, 12);
        Background = Math.Clamp(Background, 0, 2);
    }
}

static class Store
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pult");
    public static readonly string Settings = Path.Combine(Folder, "settings.json");
    public static readonly string Data = Path.Combine(Folder, "metrics.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() } };
    public static string Pack<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Unpack<T>(string text) where T:class =>
        JsonSerializer.Deserialize<T>(text, Options) ?? throw new InvalidDataException();
    public static string Read(string path, int max = 8 * 1024 * 1024)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length > max) throw new InvalidDataException("Слишком большой файл.");
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }
    public static void Save(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static Preferences Load(string path, out string? warning)
    {
        warning = null;
        if (!File.Exists(path)) return new();
        try
        {
            var prefs = Unpack<Preferences>(Read(path));
            prefs.Validate();
            return prefs;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            warning = "Ошибка настроек. Загружены стандартные профили.";
            try { File.Copy(path, path + $".{DateTime.Now:yyyyMMddHHmmss}.bak"); }
            catch (Exception) { warning += " Нет доступа для резервной копии."; }
            return new();
        }
    }
}
