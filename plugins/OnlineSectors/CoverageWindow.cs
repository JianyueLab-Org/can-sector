using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using RadarClient.Views;
using vatsys;

namespace OnlineSectors;

/// <summary>
/// 窗口 → 在线扇区：按在线管制员和配置包的接管顺序，画出各席实际覆盖的空域、呼号和频率。
/// 本席为强调色，其他在线管制员各用一种柔和的颜色，无人覆盖的为暗色。右边列出各持有者的扇区，
/// 下面是持有者所在机场的 METAR（连线时向服务器请求）。
/// </summary>
internal sealed class CoverageWindow : Window
{
    private static CoverageWindow? instance;

    public static void ShowWindow(Window owner)
    {
        if (instance == null)
        {
            instance = new CoverageWindow();
            instance.Closed += (_, _) => instance = null;
            // 第一次打开时不超过所在屏幕的 60% × 70%，低分辨率屏幕上不挡住雷达
            if (owner.Screens.ScreenFromWindow(owner) is { } screen)
            {
                var area = screen.WorkingArea;
                double scale = screen.Scaling;
                instance.Width = Math.Max(360, Math.Min(980, area.Width * 0.6 / scale));
                instance.Height = Math.Max(260, Math.Min(640, area.Height * 0.7 / scale));
            }
            instance.Show(owner);
        }
        instance.Activate();
    }

    public static void Changed() => instance?.view.Refresh();

    private readonly CoverageView view = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(10) };

    private CoverageWindow()
    {
        Title = "在线扇区";
        Width = 980;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("vatsys");
        var bar = new TitleBar { Title = "在线扇区" };
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, view } };
        timer.Tick += (_, _) => view.Refresh();
        timer.Start();
        CanClearance.MetarChanged += OnMetar;
        Closed += (_, _) => { timer.Stop(); CanClearance.MetarChanged -= OnMetar; };
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed) Close();
        }, RoutingStrategies.Tunnel);
        view.Refresh();
    }

    private void OnMetar(string icao) => Dispatcher.UIThread.Post(view.InvalidateVisual);
}

internal sealed class CoverageView : Control
{
    private static readonly Color Mine = Color.FromRgb(79, 195, 179), Uncovered = Color.FromRgb(38, 42, 46),
        Background = Color.FromRgb(17, 19, 21), TextColour = Color.FromRgb(230, 232, 234), Muted = Color.FromRgb(150, 157, 163);
    private static readonly Color[] Hues =
    [
        Color.FromRgb(122, 146, 196), Color.FromRgb(196, 156, 98), Color.FromRgb(166, 124, 184), Color.FromRgb(120, 172, 118),
        Color.FromRgb(198, 118, 118), Color.FromRgb(104, 166, 190), Color.FromRgb(186, 176, 104), Color.FromRgb(150, 136, 120),
    ];
    private static readonly Typeface Plain = new(FontFamily.Default), Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    private Dictionary<SectorsVolumes.Sector, string?> owners = [];
    private Dictionary<string, Holder> online = [];
    private readonly Dictionary<string, DateTime> requested = new(StringComparer.OrdinalIgnoreCase);

    public void Refresh()
    {
        online = Coverage.Holders();
        owners = Coverage.Owners(online);
        InvalidateVisual();
    }

    private static Color ColourOf(string? owner, string? me, List<string> order) =>
        owner == null ? Uncovered : owner == me ? Mine : Hues[Math.Max(0, order.IndexOf(owner)) % Hues.Length];

    private static FormattedText Text(string s, Typeface face, double size, Color colour, double maxWidth = double.PositiveInfinity)
    {
        var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, new SolidColorBrush(colour));
        if (!double.IsInfinity(maxWidth)) t.MaxTextWidth = Math.Max(10, maxWidth);
        return t;
    }

    public override void Render(DrawingContext g)
    {
        var bounds = new Rect(Bounds.Size);
        g.FillRectangle(new SolidColorBrush(Background), bounds);
        var sectors = Coverage.Sectors.Where(s => s.Volumes.Any(v => v.Boundary.Count > 2)).ToList();
        const double listWidth = 260;
        var area = new Rect(8, 8, Math.Max(50, bounds.Width - listWidth - 16), Math.Max(50, bounds.Height - 16));
        string? me = Coverage.Me();
        var holders = owners.Values.OfType<string>().Distinct().Order().ToList();
        if (sectors.Count == 0)
        {
            g.DrawText(Text("本配置包没有扇区数据", Bold, 13, Muted), area.TopLeft);
            return;
        }

        var pts = sectors.SelectMany(s => s.Volumes).SelectMany(v => v.Boundary).ToList();
        double latMin = pts.Min(p => p.Latitude), latMax = pts.Max(p => p.Latitude);
        double lonMin = pts.Min(p => p.Longitude), lonMax = pts.Max(p => p.Longitude);
        double k = Math.Cos((latMin + latMax) / 2 * Math.PI / 180);
        double scale = Math.Min(area.Width / Math.Max(1e-6, (lonMax - lonMin) * k), area.Height / Math.Max(1e-6, latMax - latMin));
        double ox = area.X + (area.Width - (lonMax - lonMin) * k * scale) / 2;
        double oy = area.Y + (area.Height - (latMax - latMin) * scale) / 2;
        Point P(Coordinate c) => new(ox + (c.Longitude - lonMin) * k * scale, oy + (latMax - c.Latitude) * scale);

        // 先画无人覆盖的，再画有人覆盖的区域扇区，进近、塔台在上面
        var labels = new Dictionary<string, (double Area, Point At, string Freq)>();
        foreach (var s in sectors.OrderBy(x => owners.TryGetValue(x, out var o) && o != null ? 1 : 0).ThenBy(Coverage.Layer))
        {
            owners.TryGetValue(s, out var owner);
            if (owner == null && Coverage.Layer(s) == 2) continue;   // 没人的塔台只会添乱
            var c = ColourOf(owner, me, holders);
            var fill = new SolidColorBrush(c, owner == null ? 1 : 110 / 255.0);
            var pen = new Pen(new SolidColorBrush(owner == null ? Colors.Gray : c, owner == null ? 70 / 255.0 : 200 / 255.0), Coverage.Layer(s) == 0 ? 1 : 1.4);
            foreach (var v in s.Volumes.Where(v => v.Boundary.Count > 2))
            {
                var poly = v.Boundary.Select(P).ToList();
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    ctx.BeginFigure(poly[0], true);
                    foreach (var p in poly.Skip(1)) ctx.LineTo(p);
                    ctx.EndFigure(true);
                }
                g.DrawGeometry(fill, pen, geometry);
                if (owner == null) continue;
                double a = Math.Abs(poly.Zip(poly.Skip(1).Append(poly[0]), (p, q) => p.X * q.Y - q.X * p.Y).Sum()) / 2;
                // 每个持有者只标一次，标在他最大的一块
                if (!labels.TryGetValue(owner, out var best) || a > best.Area)
                    labels[owner] = (a, new Point(poly.Average(p => p.X), poly.Average(p => p.Y)), online.TryGetValue(owner, out var h) ? h.Frequency : "");
            }
        }
        var labelBack = new SolidColorBrush(Background, 200 / 255.0);
        foreach (var (owner, l) in labels)
        {
            var text = Text((online.TryGetValue(owner, out var shown) ? shown.Callsign : owner) + "\n" + l.Freq, Bold, 12, owner == me ? Mine : TextColour);
            text.TextAlignment = TextAlignment.Center;
            var box = new Rect(l.At.X - text.Width / 2 - 2, l.At.Y - text.Height / 2, text.Width + 4, text.Height);
            g.FillRectangle(labelBack, box);
            g.DrawText(text, new Point(l.At.X - text.Width / 2, box.Y));
        }

        // 持有者列表
        double x = bounds.Width - listWidth, y = 12;
        g.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(48, 53, 58))), new Point(x - 8, 0), new Point(x - 8, bounds.Height));
        string head = me == null ? "未连线" : "本席 " + (online.TryGetValue(me, out var mine) ? mine.Callsign + " " + mine.Frequency : me + " 未挂频率");
        g.DrawText(Text(head, Bold, 13, me == null ? Muted : Mine, listWidth - 8), new Point(x, y));
        y += 24;
        foreach (var owner in holders.OrderBy(o => o == me ? 0 : 1).ThenBy(o => o))
        {
            var held = owners.Where(p => p.Value == owner).Select(p => p.Key.Name).Order().ToList();
            g.FillRectangle(new SolidColorBrush(ColourOf(owner, me, holders)), new Rect(x, y + 3, 10, 10));
            g.DrawText(Text(online.TryGetValue(owner, out var hd) ? hd.Callsign + "  " + hd.Frequency : owner, Bold, 12, TextColour), new Point(x + 16, y));
            y += 17;
            var names = Text(string.Join(" ", held), Plain, 11, Muted, listWidth - 24);
            g.DrawText(names, new Point(x + 16, y));
            y += names.Height + 8;
        }
        g.DrawText(Text($"无人覆盖 {owners.Count(p => p.Value == null)} 个扇区", Plain, 11, Muted), new Point(x, y));
        y += 22;

        // 在线管制员所在机场的天气（本席在前），机场取呼号前缀
        var airports = holders.OrderBy(o => o == me ? 0 : 1).ThenBy(o => o)
            .Select(o => (online.TryGetValue(o, out var hh) ? hh.Callsign : o).Split('_')[0].ToUpperInvariant())
            .Where(a => a.Length == 4).Distinct().ToList();
        var metars = new List<string>();
        foreach (var icao in airports)
        {
            if (CanClearance.Metar(icao) is { Length: > 0 } report) metars.Add(report);
            else if (Network.IsConnected && (!requested.TryGetValue(icao, out var at) || DateTime.UtcNow - at > TimeSpan.FromMinutes(5)))
            {
                requested[icao] = DateTime.UtcNow;
                CanClearance.RequestMetar(icao);
            }
        }
        if (metars.Count == 0) return;
        g.DrawText(Text("天气 METAR", Bold, 12, TextColour), new Point(x, y));
        y += 20;
        foreach (var m in metars)
        {
            if (y > bounds.Height - 16) break;
            var t = Text(m, Plain, 11, Muted, listWidth - 8);
            g.DrawText(t, new Point(x, y));
            y += t.Height + 6;
        }
    }
}
