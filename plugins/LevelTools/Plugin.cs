using Avalonia.Controls;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;
using vatsys.Plugin;
using LabelTypes = vatsys.Labels.LabelTypes;

namespace LevelTools;

/// <summary>
/// 高度与单位。向客户端登记（Plugins.RegisterHost），提供配置包 Labels.xml / Strips.xml 里的项，随“设置 → 单位”切换
/// （公制十米四位 0890 / 英制百英尺三位 290）：
///   标牌：LEVELTOOLS_LEVEL 当前高度、LEVELTOOLS_CFL 许可高度（左键打开高度菜单）、LEVELTOOLS_CFLLOWER 块高度下限、
///         LEVELTOOLS_GS 地速（左键切换公里每小时 / 节）、LEVELTOOLS_RFL 申请高度带单位（左键切换米 / 英尺）、
///         LEVELTOOLS_DUPE 应答机重号
///   进程单：LEVELTOOLS_RFL、LEVELTOOLS_STRIPCFL（块高度 BLK）、LEVELTOOLS_PRL、LEVELTOOLS_TAS（K0880 / N0476）
/// 配置包固定单位（Units.Fixed）时没有“单位”菜单，左键点地速、申请高度也不切换。
/// 选完落地跑道自动选进场程序见 ArrivalPick（中国大陆配置包）。
/// 另有“非管辖航迹缩略标牌”：非管辖、预激活、移交后的航迹画 Limited 标牌（中键手动展开的除外）。
/// </summary>
public sealed class Plugin : ICanPlugin, ILabelPlugin, IStripPlugin
{
    private const string Prefix = "LEVELTOOLS_";
    private MenuItem? unitsMenu, compactMenu, settings;
    private Action? syncMenu;

    public string Name => "高度与单位";

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        Units.Load(pluginDirectory);
        Plugins.RegisterHost(this);
        AsdView.LabelTypeFilter = CompactLabel;
        DuplicateSquawk.Start();
        ArrivalPick.Start(pluginDirectory);
        AddMenu(mainWindow);
    }

    public void Dispose()
    {
        Plugins.UnregisterHost(this);
        if (AsdView.LabelTypeFilter == CompactLabel) AsdView.LabelTypeFilter = null;
        DuplicateSquawk.Stop();
        ArrivalPick.Stop();
        LevelMenu.CloseCurrent();
        if (syncMenu != null) Units.Changed -= syncMenu;
        settings?.Items.Remove(unitsMenu);
        settings?.Items.Remove(compactMenu);
    }

    // ---------- 设置菜单 ----------

    private void AddMenu(MainWindow main)
    {
        settings = main.FindControl<MenuItem>("SettingsMenu");
        if (settings == null) return;
        MenuItem Radio(string text, string group, Func<bool> isOn, Action click)
        {
            var item = new MenuItem { Header = text, ToggleType = MenuItemToggleType.Radio, GroupName = group, StaysOpenOnClick = true, Tag = isOn };
            item.Click += (_, _) => click();
            return item;
        }
        var units = new MenuItem { Header = "单位", IsVisible = !Units.Fixed };
        units.Items.Add(Radio("高度：米 (m)", "can-level", () => Units.Metric, () => Units.SetMetric(true)));
        units.Items.Add(Radio("高度：英尺 (ft)", "can-level", () => !Units.Metric, () => Units.SetMetric(false)));
        units.Items.Add(new Separator());
        units.Items.Add(Radio("速度：公里/小时 (km/h)", "can-speed", () => Units.MetricSpeed, () => Units.SetMetricSpeed(true)));
        units.Items.Add(Radio("速度：节 (kt)", "can-speed", () => !Units.MetricSpeed, () => Units.SetMetricSpeed(false)));
        var compact = new MenuItem { Header = "非管辖航迹缩略标牌", ToggleType = MenuItemToggleType.CheckBox };
        compact.Click += (_, _) => Units.SetCompactLabels(!Units.CompactLabels);
        syncMenu = () =>
        {
            foreach (var item in units.Items.OfType<MenuItem>())
                if (item.Tag is Func<bool> on) item.IsChecked = on();
            compact.IsChecked = Units.CompactLabels;
        };
        syncMenu();
        Units.Changed += syncMenu;
        int at = settings.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "检查更新" });
        if (at < 0) at = settings.Items.Count;
        settings.Items.Insert(at, compact);
        settings.Items.Insert(at, units);
        unitsMenu = units;
        compactMenu = compact;
    }

    // ---------- 缩略标牌 ----------

    private static LabelTypes CompactLabel(AsdView view, Track track, FDP2.FDR? fdr, LabelTypes chosen)
    {
        if (!Units.CompactLabels || view.IsGround || fdr == null || track.ManualExtend) return chosen;
        if (chosen is not (LabelTypes.Normal or LabelTypes.Extended)) return chosen;
        return track.State is MMI.HMIStates.None or MMI.HMIStates.NonJurisdiction or MMI.HMIStates.Preactive or MMI.HMIStates.PostJurisdiction
            ? LabelTypes.Limited : chosen;
    }

    // ---------- 标牌 / 进程单项 ----------

    public void OnFDRUpdate(FDP2.FDR updated) { }

    public void OnRadarTrackUpdate(RDP.RadarTrack updated) { }

    public CustomColour? SelectASDTrackColour(Track track) => null;

    public CustomColour? SelectGroundTrackColour(Track track) => null;

    public CustomLabelItem? GetCustomLabelItem(string itemType, Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
    {
        if (itemType == null || !itemType.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        RDP.RadarTrack? rt = radarTrack ?? fdr?.CoupledTrack;
        bool metric = Units.Metric;
        switch (itemType[Prefix.Length..])
        {
            case "DUPE":
                return DuplicateSquawk.LabelItem(fdr, rt);
            case "LEVEL":
                return rt == null ? null : new CustomLabelItem { Type = itemType, Text = LevelFormat.Altitude(rt.CorrectedAltitude, metric) };
            case "GS":
            {
                if (rt == null) return null;
                var gs = new CustomLabelItem { Type = itemType, Text = LevelFormat.Speed(rt.GroundSpeed, Units.MetricSpeed) };
                if (!Units.Fixed) gs.OnMouseClick = e =>
                {
                    if (e.Button != CustomLabelItemMouseButton.Left) return;
                    e.Handled = true;
                    Units.SetMetricSpeed(!Units.MetricSpeed);
                };
                return gs;
            }
            case "RFL":
            {
                if (fdr == null || fdr.RFL <= 0) return null;
                var rfl = new CustomLabelItem { Type = itemType, Text = LevelFormat.Level(fdr.RFL, metric) + (metric ? "M" : "FT") };
                if (!Units.Fixed) rfl.OnMouseClick = e =>
                {
                    if (e.Button != CustomLabelItemMouseButton.Left) return;
                    e.Handled = true;
                    Units.SetMetric(!Units.Metric);
                };
                return rfl;
            }
            case "CFL":
            case "CFLLOWER":
            {
                if (fdr == null) return null;
                bool lower = itemType.EndsWith("LOWER", StringComparison.Ordinal);
                var item = new CustomLabelItem { Type = itemType, Text = lower ? CflLowerText(fdr, metric) : CflText(fdr, metric) };
                if (!lower && track is { NewCFL: true }) item.ForeColourIdentity = Colours.Identities.CFLHighlight;
                item.OnMouseClick = e => OnCflClick(e, fdr, fromLabel: true);
                return item;
            }
        }
        return null;
    }

    public CustomStripItem? GetCustomStripItem(string itemType, Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
    {
        if (fdr == null || itemType == null || !itemType.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        bool metric = Units.Metric;
        string? text = itemType[Prefix.Length..] switch
        {
            "RFL" => fdr.RFL > 0 ? LevelFormat.Level(fdr.RFL, metric) : "",
            "STRIPCFL" => fdr.CFLLower > 2 && fdr.CFLUpper > 2 && fdr.CFLLower != fdr.CFLUpper && !fdr.CFLVisual ? "BLK" : CflText(fdr, metric).Trim(),
            "PRL" => fdr.PRL > 0 ? LevelFormat.Level(fdr.PRL, metric) : "",
            "TAS" => fdr.TAS > 0 ? LevelFormat.Tas(fdr.TAS, Units.MetricSpeed) : "",
            _ => null
        };
        if (text == null) return null;
        var item = new CustomStripItem { Type = itemType, Text = text, ForeColourIdentity = Colours.Identities.State };
        if (itemType == Prefix + "STRIPCFL") item.OnMouseClick = e => OnCflClick(e, fdr, fromLabel: false);
        return item;
    }

    /// <summary>上限（或唯一）许可高度；许可进近（目视标志）显示 CA；空白保留列宽。</summary>
    private static string CflText(FDP2.FDR fdr, bool metric)
    {
        int width = metric ? 4 : 3;
        if (fdr.CFLVisual) return "CA".PadRight(width);
        int hi = Math.Max(fdr.CFLLower, fdr.CFLUpper);
        return hi switch
        {
            2 => "VSA".PadRight(width),
            > 2 => LevelFormat.Level(hi, metric),
            _ => new string(' ', width)
        };
    }

    /// <summary>块高度下限，供标牌的切换行。</summary>
    private static string CflLowerText(FDP2.FDR fdr, bool metric)
    {
        int lo = fdr.CFLLower, hi = fdr.CFLUpper;
        return lo > 2 && hi > 2 && lo != hi && !fdr.CFLVisual ? LevelFormat.Level(lo, metric) : "";
    }

    private static void OnCflClick(CustomLabelItemMouseClickEventArgs e, FDP2.FDR? fdr, bool fromLabel)
    {
        // 只接管左键；没有修改权限时交给客户端原有处理
        if (e.Button != CustomLabelItemMouseButton.Left || fdr is not { HavePermission: true } || LabelClick.Source is not { } source) return;
        e.Handled = true;
        LevelMenu.Open(source, LabelClick.Screen, fdr, e.Track, markNew: fromLabel);
    }
}
