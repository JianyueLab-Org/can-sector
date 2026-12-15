using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using RadarClient.Views;
using vatsys;

namespace SectorTheme;

/// <summary>
/// 地面图旋转：地面窗口菜单栏多一项“旋转”，北朝上、顺 / 逆时针 15° 和 90°，或让某条跑道方向朝上（按两端入口算真方位）。
/// 角度按机场存在客户端数据目录 SectorTheme\ground-rotation.txt，换机场或重开窗口时自动套用。
/// 地图、航迹和点击位置一起旋转（AsdView.ExtraRotation）。
/// </summary>
internal static partial class GroundRotation
{
    private static string File_ => Path.Combine(Helpers.GetClientDataFolder(), "SectorTheme", "ground-rotation.txt");
    private static readonly Dictionary<string, double> saved = new(StringComparer.OrdinalIgnoreCase);

    public static void Load()
    {
        try
        {
            if (!File.Exists(File_)) return;
            foreach (var line in File.ReadAllLines(File_))
            {
                var f = line.Split('\t');
                if (f.Length == 2 && double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) saved[f[0]] = d;
            }
        }
        catch (Exception) { }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllLines(File_, saved.Select(p => p.Key + "\t" + p.Value.ToString(CultureInfo.InvariantCulture)));
        }
        catch (Exception) { }
    }

    private static string? Key(AsdView asd) => asd.DisplayPosition is { } p ? p.ASMGCSAirport?.ICAOName is { Length: > 0 } icao ? icao : p.Name : null;

    /// <summary>给地面显示挂上旋转：载入席位时套用保存的角度；<paramref name="menuBar"/> 不为空时加“旋转”菜单。</summary>
    public static void Attach(AsdView asd, Menu? menuBar)
    {
        asd.PositionLoaded += (_, _) => Apply(asd);
        Apply(asd);
        if (menuBar == null) return;
        var menu = new MenuItem { Header = "旋转" };
        menu.SubmenuOpened += (_, e) => { if (e.Source == menu) Fill(asd, menu); };
        Fill(asd, menu);
        menuBar.Items.Add(menu);
    }

    private static void Apply(AsdView asd)
    {
        if (Key(asd) is not { } key) return;
        double want = saved.TryGetValue(key, out var d) ? d : 0;
        if (Math.Abs(asd.ExtraRotation - want) > 1e-6) asd.ExtraRotation = want;
    }

    private static void Turn(AsdView asd, Func<double, double> change)
    {
        if (Key(asd) is not { } key) return;
        double next = Norm(change(saved.TryGetValue(key, out var d) ? d : 0));
        if (Math.Abs(next) < 0.01) saved.Remove(key); else saved[key] = next;
        Save();
        Apply(asd);
    }

    private static void Fill(AsdView asd, MenuItem menu)
    {
        menu.Items.Clear();
        string? key = Key(asd);
        double turn = key != null && saved.TryGetValue(key, out var t) ? t : 0;
        MenuItem Item(string text, Func<double, double> change, bool check = false)
        {
            var item = new MenuItem { Header = text, ToggleType = check ? MenuItemToggleType.CheckBox : MenuItemToggleType.None, IsChecked = check };
            item.Click += (_, _) => Turn(asd, change);
            return item;
        }
        menu.Items.Add(Item("北朝上", _ => 0, Math.Abs(turn) < 0.01));
        menu.Items.Add(Item("顺时针 15°", v => v + 15));
        menu.Items.Add(Item("逆时针 15°", v => v - 15));
        menu.Items.Add(Item("顺时针 90°", v => v + 90));
        menu.Items.Add(Item("逆时针 90°", v => v - 90));
        var runways = RunwayBearings(asd.DisplayPosition?.ASMGCSAirport);
        if (runways.Count > 0) menu.Items.Add(new Separator());
        foreach (var (name, bearing) in runways)
        {
            double up = Norm(-bearing);   // 跑道朝上：地图转负的真方位
            menu.Items.Add(Item("跑道 " + name + " 朝上", _ => up, Math.Abs(Norm(turn - up)) < 0.5));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = $"当前 {Norm(turn):0}°", IsEnabled = false });
    }

    private static double Norm(double d)
    {
        d %= 360;
        if (d > 180) d -= 360;
        if (d <= -180) d += 360;
        return d;
    }

    /// <summary>对端入口也在配置里的每个跑道端的真方位。</summary>
    private static SortedDictionary<string, double> RunwayBearings(Airspace2.Airport? airport)
    {
        var result = new SortedDictionary<string, double>(StringComparer.Ordinal);
        if (airport?.Runways == null) return result;
        var ends = airport.Runways.Where(r => r?.LatLong != null && RunwayName().IsMatch(r.Name ?? "")).ToList();
        foreach (var a in ends)
        {
            int n = int.Parse(a.Name[..2], CultureInfo.InvariantCulture);
            int opp = (n + 18 - 1) % 36 + 1;
            string side = a.Name.Length > 2 ? a.Name[2] switch { 'L' => "R", 'R' => "L", _ => "C" } : "";
            var b = ends.FirstOrDefault(r => r.Name == opp.ToString("00", CultureInfo.InvariantCulture) + side);
            if (b != null) result[a.Name] = Conversions.CalculateTrack(a.LatLong, b.LatLong);
        }
        return result;
    }

    [GeneratedRegex(@"^\d{2}[LRC]?$")] private static partial Regex RunwayName();
}
