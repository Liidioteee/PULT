using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;

namespace Pult.Tests;

public class Checks(ITestOutputHelper log)
{
    [Fact]
    public void ColorConversionsKeepRgbAndHueAtTheEdges()
    {
        for (int r = 0;r <= 255;r += 17)
            for (int g = 0;g <= 255;g += 17)
                for (int b = 0;b <= 255;b += 17)
                {
                    var c = Color.FromRgb((byte)r,(byte)g,(byte)b);
                    Assert.Equal(c,Hsv.FromRgb(c).Rgb());
                }
        Assert.Equal("#FF0000",new Hsv(1,1,1).Hex);
        Assert.Equal(.35,Hsv.FromRgb(Colors.Black,.35).Hue);
    }

    [Fact]
    public void RecentColorsAreUniqueBoundedAndPersisted()
    {
        Preferences prefs = new();
        for (int i=0;i<14;i++) prefs.RememberColor($"#0000{i:X2}");
        prefs.RememberColor("#00000a");
        prefs.RecentColors.Insert(0,"bad");
        var saved=Store.Unpack<Preferences>(Store.Pack(prefs));
        saved.Validate();
        Assert.Equal(10,saved.RecentColors.Count);
        Assert.Equal("#00000a",saved.RecentColors.First());
        Assert.DoesNotContain("#00000A",saved.RecentColors);
    }

    [Fact]
    public void SensorListIsConsistent()
    {
        Assert.Equal(Enum.GetValues<Source>().Length, Sensor.Catalog.Distinct().Count());
        Assert.Equal(20,(int)Source.Counter);
        Assert.True(Sensor.Get(Source.PointLow).Matches("0.1%"));
        Assert.True(Sensor.Get(Source.Decode).Matches("gpu"));
        Assert.All(Sensor.All.Where(s=>s.Frames),s=>Assert.True(s.Matches("FPS")));
        Assert.Equal(8,Sensor.All.Count(s => s.Frames));
        foreach (Source id in Enum.GetValues<Source>())
        {
            var widget = Widget.Create(id);
            widget.Validate();
            Assert.Equal(id, widget.Info.Id);
        }
    }

    [Theory]
    [InlineData(608)]
    [InlineData(1440)]
    [InlineData(1920)]
    [InlineData(2752)]
    public void PlacementStaysOnScreen(double span)
    {
        foreach (var w in Profile.Game().Widgets)
        {
            var bounds = w.Bounds(span);
            Assert.True(new Rect(0,0,span,1080).Contains(bounds));
            w.Move(-25,4444,span,true);
            Assert.Equal(0,w.Bounds(span).Left);
            Assert.Equal(1080,w.Bounds(span).Bottom);
        }
    }

    [Fact]
    public void SettingsCanRecoverAfterBrokenFile()
    {
        string path = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try
        {
            var prefs = new Preferences { Active = 1 };
            prefs.Current.Name = "Тест";
            Store.Save(path,Store.Pack(prefs));
            var copy = Store.Load(path,out var warning);
            Assert.Null(warning);
            Assert.Equal(Store.Pack(prefs),Store.Pack(copy));
            Store.Save(path,"{\"Profiles\": []}");
            Assert.NotEmpty(Store.Load(path,out warning).Profiles);
            Assert.NotNull(warning);
            Assert.True(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path)+".*.bak"))
                File.Delete(file);
        }
    }

    [Fact]
    public void InvalidImportsAreRejected()
    {
        var p=Profile.Game(); p.Widgets[0].Accent="red";
        Assert.Throws<InvalidDataException>(p.Validate);
        var w=Widget.Create(Source.Text); w.Font=@"\\remote\font";
        Assert.Throws<InvalidDataException>(w.Validate);
    }
    [Theory]
    [InlineData("game.score","42.2")]
    [InlineData("level","Лес")]
    [InlineData("missing","—")]
    [InlineData("game","—")]
    public void CustomMetrics(string path,string expected)
    {
        using var root=JsonDocument.Parse("""{"game":{"score":42.23},"level":"Лес"}""");
        Assert.Equal(expected, Reading.FromJson(root.RootElement,path).Format(1));
    }

    [Fact]
    public void PresentMonGroupsByProcessAndSwapChainAndDropsStaleSamples()
    {
        var series=new FrameSeries();
        series.Add("Application,ProcessID,SwapChainAddress,msBetweenPresents",0,17);
        for (int i=0;i<99;i++) series.Add("Test,17,A,10.0",i*10,17);
        series.Add("Test,17,A,30.0",990,17);
        for (int i=0;i<140;i++) series.Add("Other,18,A,2.0",995,17);
        series.Add("Test,17,B,3.0",995,17);
        var data=series.Read(1000);
        Assert.NotNull(data);
        Assert.Equal(10.2,data.Value.Ms,3);
        Assert.Equal(1000/10.2,data.Value.Fps,3);
        Assert.Equal(1000d/30,data.Value.Low!.Value,3);
        Assert.Null(series.Read(7000));
        Assert.True(FrameMonitor.Installed());
    }

    [Fact]
    public void FpsOnlyPromptsOnceAfterAConfirmedDenial()
    {
        var permission = new FramePermission();
        var prefs = Store.Unpack<Preferences>("{}");
        Assert.True(prefs.AutoRequestFps);
        Assert.False(permission.TryBegin(prefs, running:false, denied:true, retry:false));
        Assert.False(permission.TryBegin(prefs, running:true, denied:false, retry:false));
        Assert.False(FrameMonitor.IsAccessError("error: could not open file"));
        Assert.False(FrameMonitor.IsAccessError("warning: PresentMon requires elevated privilege"));
        Assert.True(FrameMonitor.IsAccessError("error: failed to start trace session: access denied."));
        Assert.True(permission.TryBegin(prefs,true,true,false));
        Assert.False(permission.TryBegin(prefs,true,true,false));
        Assert.False(permission.TryBegin(prefs,false,false,false));
        prefs.Active = 1;
        Assert.False(permission.TryBegin(prefs,true,true,false));
        Assert.True(permission.TryBegin(prefs,true,true,true));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FpsPermissionRespectsVisibilityAndPreference(int source)
    {
        var prefs = new Preferences { AutoRequestFps = false };
        var permission = new FramePermission();
        var w = Widget.Create((Source)source);
        prefs.Current.Widgets = [w];
        Assert.False(permission.TryBegin(prefs,true,true,false));
        prefs.AutoRequestFps = true;
        w.Visible = false;
        Assert.False(permission.TryBegin(prefs,true,true,false));
        w.Visible = true;
        w.SetSource(Source.Cpu);
        Assert.False(permission.TryBegin(prefs,true,true,false));
        w.SetSource((Source)source);
        Assert.True(permission.TryBegin(prefs,true,true,false));
    }

    [Fact]
    [Trait("Category","Desktop")]
    public async Task FrameWorkerUsesPrivateChannelAndStopsOnDisconnect()
    {
        var id=Guid.NewGuid();
        var pipe=new NamedPipeServerStream("Pult.Frames."+id.ToString("N"),PipeDirection.InOut,1,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var worker=Task.Run(()=>FrameAccess.Serve(id,(uint)Environment.ProcessId));
        using (pipe)
        {
            await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(6));
            var sample=await FrameAccess.Exchange(pipe,false);
            Assert.Null(sample.Data);
            Assert.NotEmpty(sample.Status);
        }
        await worker.WaitAsync(TimeSpan.FromSeconds(3));
    }
    [Fact]
    public void FrameStatisticsUseSeparateWindows()
    {
        var frames = new FrameSeries();
        frames.Add("Application,ProcessID,SwapChainAddress,MsBetweenPresents",0,5);
        frames.Add("test,5,A,70",0,5);
        for (int i=1;i<999;i++) frames.Add("test,5,A,10",i*10,5);
        Assert.Null(frames.Read(9980)!.Value.PointLow);
        frames.Add("test,5,A,40",9990,5);
        var data=frames.Read(9990)!.Value;
        Assert.Equal(1000d/70,data.PointLow!.Value,4);
        Assert.Equal(10,data.P99);
        Assert.Equal(40,data.Maximum);
        Assert.Equal(100d/501,data.SlowPercent,4);
        Assert.Equal(501000d/5040,data.Average,4);
    }

    [Fact]
    public void PingHistoryCountsOnlyCompletedProbesAndAgesOutLosses()
    {
        var p=new PingHistory();
        Assert.Null(p.Loss);
        p.Record(12); p.Record(null);
        Assert.Equal(50,p.Loss);
        Assert.Null(p.Jitter);
        p.Record(18); p.Record(16);
        Assert.Equal(4,p.Jitter);
        for (int i=0;i<30;i++) p.Record(18);
        Assert.Equal(0,p.Loss);
        Assert.Equal(0,p.Jitter);
        Assert.Equal("Loss:localhost", new Widget { Source=Source.Loss,Input=" localhost " }.Key);
    }

    [Fact]
    public void CountersIgnoreTotalForPeakAndConvertUnits()
    {
        Dictionary<string,Reading> result = [];
        SystemMetrics.Read(result, _=>true, path => path switch
        {
            @"\Processor(*)\% Processor Time" => new() { ["_Total"]=99,["0"]=12,["1"]=87 },
            @"\PhysicalDisk(_Total)\Disk Read Bytes/sec" => new() { ["_Total"]=3_200_000 },
            @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer" => new() { ["_Total"]=.0015 },
            _ => []
        });
        Assert.Equal(87,result["CpuPeak"].Number);
        Assert.Equal(12,result["CpuThread:0"].Number);
        Assert.Equal("3.2",result["DiskRead"].Format(1));
        Assert.Equal("1.50",result["DiskLatency"].Format(2));
    }

    [Fact]
    public void SamplesRealSystemCounters()
    {
        using var sampler = new Sampler();
        var items = Sensor.All.Where(s=>!s.Host && !s.Custom).Select(s=>Widget.Create(s.Id))
            .Append(Widget.Create(Source.Counter)).ToArray();
        sampler.Sample(items,false,false);
        Thread.Sleep(500);
        var values=sampler.Sample(items,false,false);
        foreach (var w in items)
            log.WriteLine($"{w.Source} {values.GetValueOrDefault(w.Key).Format(w.Precision)}");
        Assert.True(values["MemoryFree"].Number>0);
        Assert.True(values["Memory"].Number>0);
        Assert.InRange(values["Cpu"].Number!.Value,0,100);
    }

    [Fact]
    [Trait("Category","Desktop")]
    public void DesktopPreviewAndPointer()
    {
        Exception? error=null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();
                var prefs=new Preferences();
                var window = new MainWindow(prefs,true){ Width=1440,Height=880, ShowActivated=false,ShowInTaskbar=false };
                app.MainWindow=window;
                window.Show();
                void Render(string name, Window? target = null)
                {
                    var surface=target ?? window;
                    var root = (FrameworkElement)surface.Content;
                    for (int attempt=0;attempt<10;attempt++)
                    {
                        surface.UpdateLayout();
                        window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                        if (root.IsMeasureValid && root.IsArrangeValid) break;
                    }
                    string? folder=Environment.GetEnvironmentVariable("PULT_TEST_OUTPUT");
                    if (string.IsNullOrEmpty(folder)) return;
                    var image=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);
                    image.Render(root);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var file=File.Create(Path.Combine(folder,name+".png")); png.Save(file);
                }
                IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
                {
                    if (root is T match) yield return match;
                    for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                        foreach (var item in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return item;
                }
                void Click(string hint)
                {
                    var button=Find<Button>(window).First(b=>b.ToolTip?.ToString()?.StartsWith(hint)==true);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                }
                Render("Editor");
                void Pick(string hint, bool accept)
                {
                    Exception? failure = null;
                    window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(() =>
                    {
                        var d = window.OwnedWindows.OfType<Window>().Single();
                        try
                        {
                            d.UpdateLayout();
                            var inputs=Find<TextBox>(d).ToDictionary(b=>b.Name);
                            var confirm=Find<Button>(d).Single(b=>b.IsDefault);
                            var surfaces=Find<ColorSurface>(d).ToArray();
                            Assert.Equal(2,surfaces.Length);
                            surfaces[1].Pick(new Point(surfaces[1].ActualWidth/3,0));
                            surfaces[0].Pick(new Point(surfaces[0].ActualWidth,0));
                            Assert.Equal("#00FF00",inputs["Hex"].Text);
                            inputs["G"].Text="256";
                            Assert.False(confirm.IsEnabled);
                            inputs["G"].Text="120";
                            Assert.Equal("#007800",inputs["Hex"].Text);
                            inputs["Hex"].Text="nothex";
                            Assert.False(confirm.IsEnabled);
                            inputs["Hex"].Text="#52C2FE";
                            Assert.Equal("254",inputs["B"].Text);
                            Assert.True(confirm.IsEnabled);
                            if (hint=="Цвет акцента" && accept) Render("Palette",d);
                            if (hint=="Цвет фона") Render("PaletteRecent",d);
                            if (accept) confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            else d.Close();
                        }
                        catch (Exception ex) { failure=ex; d.Close(); }
                    }));
                    Click(hint);
                    Assert.Null(failure);
                }
                var original = Store.Pack(prefs);
                Pick("Цвет акцента",false);
                Assert.Equal(original,Store.Pack(prefs));
                Pick("Цвет акцента",true);
                Assert.Equal("#52C2FE",prefs.Current.Widgets[0].Accent);
                Assert.Equal("#52C2FE",Assert.Single(prefs.RecentColors));
                Pick("Цвет фона",false);
                Pick("Цвет значения",false);
                Click("Отменить");
                Assert.Equal(Sensor.Lime,prefs.Current.Widgets[0].Accent);
                prefs.Current.Widgets[0].Alert=true;
                window.Navigate(0); window.UpdateLayout();
                Pick("Цвет предупреждения",false);
                prefs.Current.Widgets[0].Alert=false;
                Click("Дублировать");
                Assert.Equal(7,prefs.Current.Widgets.Count);
                Click("Отменить");
                Assert.Equal(6,prefs.Current.Widgets.Count);
                Click("Повторить");
                Assert.Equal(7,prefs.Current.Widgets.Count);
                Click("Удалить");
                Assert.Equal(6,prefs.Current.Widgets.Count);
                Click("Скрыть");
                Assert.Single(prefs.Current.Widgets,v=>!v.Visible);
                Click("Показать");
                var profile=Find<ComboBox>(window).First(c=>c.SelectedValue?.ToString()=="Игровой");
                profile.SelectedIndex=1;
                window.UpdateLayout();
                window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                Assert.Equal(3,prefs.Current.Widgets.Count);
                Render("Minimal");
                profile=Find<ComboBox>(window).First(c=>c.Items.Contains("Минимализм"));
                Assert.Equal("Минимализм",profile.SelectedItem);
                profile.SelectedIndex=0;
                window.UpdateLayout();
                window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                window.Navigate(1); Render("Sensors");
                var search=Find<TextBox>(window).Single();
                search.Text="IOPS";
                window.UpdateLayout();
                Assert.Equal(2,Find<Button>(window).Count(b=>b.ToolTip?.ToString()=="Добавить на холст"));
                search.Text="";
                Assert.DoesNotContain(Find<Button>(window),b=>b.IsVisible && b.Content?.ToString()=="Разрешить доступ к FPS");
                window.Navigate(2); Render("Settings");
                var automatic = Find<CheckBox>(window).Single(c => c.Content.ToString()!.Contains("доступ к FPS"));
                Assert.True(automatic.IsChecked);
                automatic.IsChecked=false;
                automatic.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Assert.False(prefs.AutoRequestFps);
                window.Navigate(1); window.Navigate(0);
                window.Width=1000; window.Height=635; Render("Compact");

                var w=Widget.Create(Source.Cpu);
                w.Move(0,0,1920);
                var tile = new OverlayTile(w,new DataFeed());
                var pt=window.PointToScreen(new Point(120,120));
                var point = new System.Drawing.Point((int)pt.X,(int)pt.Y);
                var focus=Native.GetForegroundWindow();
                var before=Native.WindowFromPoint(point);
                tile.Position(new System.Drawing.Rectangle(point.X-100,point.Y-40,1920,1080));
                window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                var after = Native.WindowFromPoint(point);
                Assert.Equal(OverlayTile.Required,Native.GetWindowLong(tile.Handle,-20) & OverlayTile.Required);
                Assert.Equal(focus,Native.GetForegroundWindow());
                Assert.NotEqual(tile.Handle,after);
                Assert.NotEqual(IntPtr.Zero, before);
                Assert.Equal(before,after);
                Assert.InRange(tile.ActualWidth * VisualTreeHelper.GetDpi(tile).DpiScaleX,418,422);
                tile.Close();
                Click("Вывести виджеты");
                Assert.False(window.IsVisible);
                var tiles=app.Windows.OfType<OverlayTile>().ToList();
                Assert.Equal(6,tiles.Count);
                Assert.All(tiles, t=> { Assert.True(t.IsVisible); Assert.False(t.View.Demo); });
                window.Show();
                window.UpdateLayout();
                Click("Выключить оверлей");
                Assert.Empty(app.Windows.OfType<OverlayTile>());
                window.Close();
                app.Shutdown();
            }
            catch(Exception e) { error=e; }
        }) {IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(45000));
        Assert.Null(error);
    }
}
