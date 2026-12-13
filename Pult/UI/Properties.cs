namespace Pult;

sealed partial class MainWindow
{
    void Inspect()
    {
        properties.Children.Clear();
        void Put(FrameworkElement e) => properties.Children.Add(e);
        void Section(string title)
        {
            Put(Rule().Space(0,7,0,15)); Put(T(title,14,White,true).Space(0,0,0,14));
        }
        if (selected is not { } w)
        {
            Put(Paragraph("Выберите виджет на холсте или добавьте новый.").Space(0,20)); return;
        }
        var span = Span;
        void Adjust(string id) => Commit(id,false);
        var source = Select(Sensor.All.Select(s => s.Name),(int)w.Source,i => { w.SetSource((Source)i); Commit(); });
        Put(Field("Источник данных",source).Space(0,16,0,14));
        string? hint = w.Source switch
        {
            Source.Ping => "Адрес узла · пусто для шлюза",
            Source.Json => "Путь к полю в metrics.json",
            Source.Text => "Текст виджета",
            Source.Counter => "Локальный путь PDH",
            _ => null
        };
        if (hint != null)
        {
            Put(Field(hint,Entry(w.Input,v => { w.Input = v; Adjust("input"); })));
            if (w.Source == Source.Json)
                Put(Btn("Открыть папку данных",OpenFolder,Store.Data,FieldColor).Space(0,0,0,14));
        }
        Put(Split((-1,Field("Подпись",Entry(w.Label,v=> { w.Label=v; Adjust("label"); },48)).Space(0,0,8,13)),
            (-1,Field("Единица",Entry(w.Unit,v=> { w.Unit=v; Adjust("unit"); },24)))));
        if (!w.Info.IsText)
        {
            var styles = new UniformGrid { Columns = 4 };
            for (int i=0; i<4; i++)
            {
                var m = (Meter)i;
                var active = m == w.Meter; var color = active ? Green : Muted;
                var icon = I(new[]{"text","graph","bar","ring"}[i],20,color);
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                var label = T(new[]{"Число","График","Шкала","Кольцо"}[i],11,color,true);
                label.TextAlignment = TextAlignment.Center;
                var btn = Btn(Stack(icon,label.Space(0,4)),() => { w.Meter=m; Commit(); },null,active ? "#283322" : FieldColor);
                btn.BorderBrush = B(active ? "#769848" : Line); btn.Height = 60; btn.Padding = new(0);
                styles.Children.Add(btn.Space(i==0 ? 0 : 3,0,i==3 ? 0 : 3));
            }
            Put(Field("Вид",styles));
        }

        Section("Положение и размер");
        var r = w.Bounds(span);
        void ChangeRect(double x,double y,int width,int height)
        {
            w.Width = width; w.Height = height; w.Move(x,y,span); Commit();
        }
        Put(Split((-1,Number("X",r.X,0,span-r.Width,v => ChangeRect(v,r.Y,w.Width,w.Height)).Space(0,0,8,13)),
            (-1,Number("Y",r.Y,0,1080-r.Height,v => ChangeRect(r.X,v,w.Width,w.Height)))));
        Put(Split((-1, Number("Ширина",w.Width,80,Math.Min(1920,span),v => ChangeRect(r.X,r.Y,(int)v,w.Height)).Space(0,0,8,13)),
            (-1,Number("Высота",w.Height,30,600,v => ChangeRect(r.X,r.Y,w.Width,(int)v)))));
        Section("Оформление");
        Put(T("Цвет акцента",12,Muted).Space(0,0,0,8));
        var colors = new UniformGrid { Rows = 1 };
        foreach (var color in new[]{Green,Sensor.Mint,Sensor.Blue,Sensor.Lilac,Sensor.Pink,Sensor.Orange,Sensor.Snow})
        {
            var sample = Box(null,color,11); sample.Height = sample.Width = 22;
            var frame = Box(sample,PanelColor,16,3,color == w.Accent ? White : PanelColor);
            var b = Btn(frame,() => { w.Accent=color; Commit(); },color);
            b.Padding = new(0); colors.Children.Add(b);
        }
        Put(colors.Space(0,0,0,14));
        Put(RangeField("Непрозрачность фона",0,100,w.Alpha,v => { w.Alpha=v; Adjust("alpha"); }));
        Put(RangeField("Скругление",0,100,w.Radius,v=> { w.Radius=v; Adjust("radius"); },""));
        Put(Colors("Акцент",w.Accent,v=>w.Accent=v));
        Put(Colors("Значение",w.Foreground,v=>w.Foreground=v));
        Put(Colors("Фон",w.Background,v=>w.Background=v));
        Put(RangeField("Непрозрачность виджета",5,100,w.Opacity,v=> { w.Opacity=v; Adjust("opacity"); }));
        Put(Toggle("Значок",w.Icon,v=> { w.Icon=v; Commit(); }).Space(0,0,0,10));
        Section("Типографика");
        var fonts = FontList.Value.Contains(w.Font) ? FontList.Value : [.. FontList.Value, w.Font];
        Put(Field("Шрифт",Select(fonts,Array.IndexOf(fonts,w.Font),i=> { w.Font=fonts[i]; Commit(); })));
        Put(Number("Размер шрифта",w.FontSize,10,250,v=> { w.FontSize=(int)v; Commit(); }));
        Put(Toggle("Полужирные цифры",w.Bold,v=> { w.Bold=v; Commit(); }).Space(0,0,0,10));
        if (w.Info.IsText) return;
        Section("Показания");
        Put(Number("Знаков после запятой",w.Precision,0,5,v=> { w.Precision=(int)v; Commit(); }));
        if (w.Meter != Meter.Value)
            Put(Number("Максимум шкалы",w.Max,.001,1e15,v=> { w.Max=v; Commit(); },false));
        Put(Toggle("Цвет по порогу",w.Alert,v => { w.Alert=v; Commit(); }).Space(0,0,0,12));
        if (w.Alert)
        {
            Put(Split((-1,Field("Условие",Select(["Выше","Ниже"],w.Below ? 1 : 0,i =>{ w.Below=i==1; Commit(); })).Space(0,0,8,13)),
                (-1,Number("Порог",w.Threshold,-1e12,1e12,v => { w.Threshold=v; Commit(); },false))));
            Put(Colors("При срабатывании",w.AlertColor,v=>w.AlertColor=v));
        }
    }

    static readonly Lazy<string[]> FontList = new(() =>
        new[]{"Segoe UI","Bahnschrift","Cascadia Mono","Consolas","Arial","Verdana","Tahoma","Calibri","Georgia"}
            .Concat(Fonts.SystemFontFamilies.Select(f => f.Source).Where(s => s.Length <= 100 && s.IndexOfAny(['/', '\\', ':', '#', ',']) < 0))
            .Distinct().ToArray());

    FrameworkElement Colors(string name,string current,Action<string> apply)
    {
        var chip = Box(null,current,5); chip.Width = chip.Height = 23;
        var hex = new TextBox { Text = current, MaxLength = 7, Width = 87, FontFamily = new FontFamily("Consolas") };
        hex.LostKeyboardFocus += (_,_) =>
        {
            var s = "#" + hex.Text.Trim().TrimStart('#').ToUpperInvariant();
            if (Widget.IsColor(s) && s != current) { apply(s); Commit(); }
            else hex.Text = current;
        };
        hex.KeyDown += (_,e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
        var choose = Btn(chip, () =>
        {
            using var dialog = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(current) };
            if (dialog.ShowDialog() == Forms.DialogResult.OK)
            {
                var c=dialog.Color;
                apply($"#{c.R:X2}{c.G:X2}{c.B:X2}"); Commit();
            }
        },"Выбрать цвет");
        choose.Padding = new(4);
        return Pair(T(name,12,Muted),Row(choose.Space(0,0,5),hex)).Space(0,0,0,9);
    }
}
