using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;

namespace RDF;

/// <summary>
/// 无线电测向：在雷达上圈出正在通话的航空器；在画面外时从画面中心向它画一条线；几架同时发话时换颜色。
/// 按住鼠标中键再显示上一次发话的航空器。
/// 发话人取自 CAN 语音：客户端把语音里的 CAN ID 换成呼号，放在 VSCSFrequency.ReceivingCallsigns。
/// 功能仿 chembergj/RDF（EuroScope 插件），代码另写。
/// </summary>
public sealed class Plugin : ICanPlugin
{
    private readonly HashSet<AsdView> views = [];
    private readonly List<IDisposable> handlers = [];
    // 定时读取而不用 ReceivingChanged：HF 不用静噪时 Receiving 一直为真，没有事件
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private HashSet<string> talking = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> previous = new(StringComparer.OrdinalIgnoreCase);
    private bool recall;
    private MenuItem? settings, item;

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        Options.Load();
        settings = mainWindow.FindControl<MenuItem>("SettingsMenu");
        if (settings != null)
        {
            var menu = new MenuItem { Header = "RDF 测向", ToggleType = MenuItemToggleType.CheckBox, IsChecked = Options.Enabled };
            menu.Click += (_, _) => { Options.SetEnabled(!Options.Enabled); menu.IsChecked = Options.Enabled; Redraw(); };
            int at = settings.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "检查更新" });
            settings.Items.Insert(at < 0 ? settings.Items.Count : at, menu);
            item = menu;
        }
        // 只旁听中键，不拦截：平移、标牌操作照常
        handlers.Add(InputElement.PointerPressedEvent.AddClassHandler<AsdView>((view, e) =>
        {
            if (e.GetCurrentPoint(view).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed) return;
            Attach(view);
            Recall(true);
        }, RoutingStrategies.Tunnel, handledEventsToo: true));
        handlers.Add(InputElement.PointerReleasedEvent.AddClassHandler<AsdView>((_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Middle) Recall(false);
        }, RoutingStrategies.Tunnel, handledEventsToo: true));
        handlers.Add(InputElement.PointerCaptureLostEvent.AddClassHandler<AsdView>((_, _) => Recall(false), handledEventsToo: true));
        timer.Tick += OnTick;
        timer.Start();
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= OnTick;
        foreach (var h in handlers) h.Dispose();
        handlers.Clear();
        foreach (var view in views)
        {
            view.DrawOverlay -= Paint;
            view.InvalidateVisual();
        }
        views.Clear();
        settings?.Items.Remove(item);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = Audio.VSCSFrequencies.Where(f => f.Receive && f.Receiving).SelectMany(f => f.ReceivingCallsigns)
            .Where(c => Find(c) != null)   // 管制员没有航迹，不算
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (now.SetEquals(talking)) return;
        if (now.Count == 0) previous = talking;
        talking = now;
        // 雷达窗口和地面显示随时会新开，每次有人开始发话时补挂
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            foreach (var view in desktop.Windows.SelectMany(w => w.GetVisualDescendants()).OfType<AsdView>().ToList()) Attach(view);
        Redraw();
    }

    private static Track? Find(string callsign) =>
        Traffic.Tracks.FirstOrDefault(t => string.Equals(t.Callsign, callsign, StringComparison.OrdinalIgnoreCase));

    private void Attach(AsdView view)
    {
        if (!views.Add(view)) return;
        view.DrawOverlay += Paint;
        if (TopLevel.GetTopLevel(view) is Window window)
            window.Closed += (_, _) => { if (views.Remove(view)) view.DrawOverlay -= Paint; };
    }

    private void Recall(bool on)
    {
        if (recall == on) return;
        recall = on;
        Redraw();
    }

    private void Redraw()
    {
        foreach (var view in views) view.InvalidateVisual();
    }

    private void Paint(AsdView view, DrawingContext ctx)
    {
        if (!Options.Enabled || !Profile.Loaded) return;
        var shown = talking.Count > 0 ? talking : recall ? previous : [];
        if (shown.Count == 0) return;
        var pen = new Pen(new SolidColorBrush(shown.Count > 1 ? Options.Concurrent : Options.Single), 1.5);
        var area = new Rect(view.Bounds.Size);
        foreach (var callsign in shown)
        {
            if (Find(callsign)?.GetRadarTrack() is not { LatLong: not null } radar || view.IsGround && radar.Cancelled) continue;
            var at = view.ProjectLocation(Location(radar));
            if (!double.IsFinite(at.X) || !double.IsFinite(at.Y)) continue;
            if (area.Contains(at)) ctx.DrawEllipse(null, pen, at, Options.Radius, Options.Radius);
            else if (!view.IsGround) ctx.DrawLine(pen, area.Center, Edge(area, at));   // 地面图上只圈画面内的
        }
    }

    /// <summary>外推中（Coasting）的航迹按客户端画符号的同一位置。</summary>
    private static Coordinate Location(RDP.RadarTrack radar) => radar.Coasting
        ? Conversions.CalculateLLFromBearingRange(radar.LatLong,
            radar.GroundSpeed * Math.Clamp((DateTime.UtcNow - radar.Timestamp).TotalHours, 0, 25.3 / 3600), radar.Heading)
        : radar.LatLong;

    /// <summary>从画面中心指向 <paramref name="to"/> 的线与画面边缘的交点。</summary>
    private static Point Edge(Rect area, Point to)
    {
        var d = to - area.Center;
        double k = Math.Min(d.X == 0 ? double.MaxValue : area.Width / 2 / Math.Abs(d.X), d.Y == 0 ? double.MaxValue : area.Height / 2 / Math.Abs(d.Y));
        return area.Center + d * k;
    }
}
