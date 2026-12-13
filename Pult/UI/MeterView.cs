namespace Pult;

sealed class DataFeed
{
    readonly Dictionary<string, Queue<double>> series = [];
    Dictionary<string, Reading> values = [];
    public void Update(Dictionary<string, Reading> readings)
    {
        values = readings;
        foreach (var old in series.Keys.Except(values.Keys).ToList()) series.Remove(old);
        foreach (var (key, value) in values)
        {
            if (value.Number is not { } n || !double.IsFinite(n)) continue;
            if (!series.TryGetValue(key, out var samples)) series[key] = samples = new();
            samples.Enqueue(n);
            if (samples.Count > 42) samples.Dequeue();
        }
    }
    public Reading Read(Widget w, bool demo = false)
    {
        if (w.Source == Source.Text) return new(null, w.Input);
        if (!demo) return values.GetValueOrDefault(w.Key);
        return w.Source switch
        {
            Source.Clock => new(null,"21:48"),
            Source.Date => new(null, DateTime.Today.ToString("dd.MM.yyyy")),
            Source.Session or Source.Uptime => new(null,"01:27:56"),
            _ => new(w.Info.Sample)
        };
    }
    public double[] History(Widget w, bool demo)
    {
        if (!demo) return series.TryGetValue(w.Key, out var s) ? s.ToArray() : [];
        var random = new Random(11 + (int)w.Source);
        return Enumerable.Range(0, 40).Select(i => w.Info.Sample * (.92 + .16 * random.NextDouble() + .06 * Math.Sin(i * .6))).ToArray();
    }
}

sealed class MeterView(Widget widget, DataFeed feed) : FrameworkElement
{
    public readonly Widget Widget = widget;
    public bool Demo;
    static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    static Pen Stroke(Brush b, double width) => new(b, width)
        { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var w = Widget;
        double width = w.Width, height = w.Height;
        dc.PushTransform(new ScaleTransform(ActualWidth / width, ActualHeight / height));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
        dc.PushOpacity(w.Opacity / 100d);
        dc.PushOpacity(w.Alpha / 100d);
        dc.DrawRoundedRectangle(B(w.Background), null, new(0, 0, width, height), w.Radius, w.Radius);
        dc.Pop();
        var data = feed.Read(w, Demo);
        bool alert = w.Alert && data.Number is { } n && (w.Below ? n < w.Threshold : n > w.Threshold);
        var accent = B(alert ? w.AlertColor : w.Accent);
        var fg = alert ? accent : B(w.Foreground);
        var face = new FontFamily(w.Font);
        var weight = w.Bold ? FontWeights.Bold : FontWeights.Normal;
        FormattedText Text(string text, double size, Brush brush, FontWeight bold) => new(text, Culture, FlowDirection.LeftToRight,
            new Typeface(face, FontStyles.Normal, bold, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        var label = Text(w.Label, w.FontSize * .78, accent, FontWeights.SemiBold);
        var value = Text(data.Format(w.Precision), w.FontSize, fg, weight);
        var unit = Text(w.Unit, w.FontSize * .72, fg, FontWeights.SemiBold);
        var pad = Math.Min(width * .066, height * .255);
        var icon = w.Icon ? w.FontSize : 0;
        var gap = w.FontSize * .32;
        var left = (w.Icon ? icon + gap : 0) + (label.Width > 0 ? label.Width + gap : 0);
        var right = value.Width + (unit.Width > 0 ? gap * .5 + unit.Width : 0);
        double visual = w.Meter switch
        {
            Meter.Ring => Math.Min(width * .23, height * .60),
            Meter.Bar or Meter.Graph => width * .30,
            _ => 0
        };
        double available = width - pad * 2 - visual - (visual > 0 ? Math.Min(gap * 1.3, width * .06) : 0);
        double scale = Math.Min(1, Math.Min((height * .92) / Math.Max(1, value.Height), available / Math.Max(1,left + right)));
        double x = pad, mid = height / 2;
        void Draw(FormattedText text, double at, double shift = 0)
        {
            dc.PushTransform(new TranslateTransform(at, mid + (shift - text.Height / 2) * scale));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawText(text, new Point()); dc.Pop(); dc.Pop();
        }
        if (w.Icon)
        {
            var sz = icon * scale;
            dc.PushTransform(new TranslateTransform(x, mid - sz / 2));
            dc.PushTransform(new ScaleTransform(sz / 24, sz / 24));
            dc.DrawGeometry(null, Stroke(accent, 2.15), Glyph(w.Info.Icon));
            dc.Pop(); dc.Pop();
            x += (icon + gap) * scale;
        }
        if (label.Width > 0) Draw(label, x);
        x = pad + available - right * scale;
        if (left == 0) x = pad + (available - right * scale) / 2;
        Draw(value, x);
        if (unit.Width > 0) Draw(unit, x + (value.Width + gap * .5) * scale, w.FontSize * .085);

        var ratio = Math.Clamp((data.Number ?? 0) / w.Max, 0, 1);
        var start = width - pad - visual;
        if (w.Meter == Meter.Bar)
        {
            var h = Math.Min(13, height * .125);
            dc.DrawRoundedRectangle(B("#42BAC3D2"), null, new(start, mid - h/2, visual,h), h/2,h/2);
            dc.DrawRoundedRectangle(accent, null, new(start, mid - h/2, visual * ratio,h), h/2,h/2);
        }
        if (w.Meter == Meter.Graph && data.Number.HasValue)
        {
            var samples = feed.History(w, Demo);
            if (samples.Length > 1)
            {
                double low = samples.Min(), high = samples.Max();
                var range = Math.Max(high - low, .03 * w.Max);
                var points = samples.Select((v,i) => new Point(start + visual * i/(samples.Length-1),
                    mid - height * .43 * ((v-low) - (high-low)/2) / range)).ToArray();
                var line = new StreamGeometry();
                using (var ctx = line.Open())
                {
                    ctx.BeginFigure(points[0], true, false);
                    ctx.PolyLineTo(points.Skip(1).ToList(), true, false);
                    ctx.LineTo(new(start + visual,height * .81), false, false);
                    ctx.LineTo(new(start,height * .81), false, false);
                }
                var fade = new LinearGradientBrush(accent.Color, Colors.Transparent, 90) { Opacity = .38 };
                dc.DrawGeometry(fade, Stroke(accent, Math.Min(4, height * .052)), line);
            }
        }
        if (w.Meter == Meter.Ring)
        {
            var r = visual / 2;
            var center = new Point(start+r, mid);
            dc.DrawEllipse(null, Stroke(B("#42BAC3D2"), r * .26), center, r,r);
            if (ratio > 0)
            {
                var a = Math.Min(.99999, ratio) * Math.PI * 2;
                var arc = new StreamGeometry();
                using (var ctx = arc.Open())
                {
                    ctx.BeginFigure(new(center.X, mid-r), false, false);
                    ctx.ArcTo(new(center.X + r*Math.Sin(a),mid-r*Math.Cos(a)), new(r,r), 0,
                        ratio > .5, SweepDirection.Clockwise, true, false);
                }
                dc.DrawGeometry(null, Stroke(accent,r * .26), arc);
            }
        }
        dc.Pop(); dc.Pop(); dc.Pop();
    }
}
