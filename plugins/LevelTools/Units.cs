using vatsys;

namespace LevelTools;

/// <summary>
/// 显示单位：高度米 / 英尺，速度公里每小时 / 节，非管辖航迹缩略标牌。
/// 存在客户端数据目录 LevelTools\units.txt；默认米、公里每小时、缩略标牌开。
/// 配置包目录里有 Units.txt（同样的写法，如 RJJJ 的 level=ft、speed=kt）时以它为默认，选择另存 units-<配置包>.txt。
/// Units.txt 里写 fixed=on 时单位固定，不提供任何切换，也不读以前保存的单位（只记缩略标牌）。
/// 只改显示：计划和网络上的高度、速度始终是英尺和节。
/// </summary>
internal static class Units
{
    private static string fileName = "units.txt";
    private static string File_ => Path.Combine(Helpers.GetClientDataFolder(), "LevelTools", fileName);

    public static bool Metric { get; private set; } = true;
    public static bool MetricSpeed { get; private set; } = true;
    public static bool CompactLabels { get; private set; } = true;
    /// <summary>配置包固定单位（RJJJ：英尺、节），不能切换。</summary>
    public static bool Fixed { get; private set; }

    public static event Action? Changed;

    /// <param name="pluginDirectory">插件目录：&lt;配置包&gt;\CanPlugins\LevelTools。</param>
    public static void Load(string pluginDirectory)
    {
        var profile = new DirectoryInfo(pluginDirectory).Parent?.Parent;
        if (profile != null && Path.Combine(profile.FullName, "Units.txt") is var defaults && File.Exists(defaults))
        {
            fileName = $"units-{profile.Name}.txt";
            Read(defaults, isDefaults: true);
        }
        Read(File_, isDefaults: false);
    }

    private static void Read(string path, bool isDefaults)
    {
        try
        {
            if (!File.Exists(path)) return;
            foreach (var line in File.ReadAllLines(path))
            {
                var kv = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (kv.Length != 2) continue;
                switch (kv[0])
                {
                    case "fixed": if (isDefaults) Fixed = kv[1] == "on"; break;
                    case "level" or "speed" when Fixed && !isDefaults: break;
                    case "level": Metric = kv[1] != "ft"; break;
                    case "speed": MetricSpeed = kv[1] != "kt"; break;
                    case "compact": CompactLabels = kv[1] != "off"; break;
                }
            }
        }
        catch (Exception) { }
    }

    public static void SetMetric(bool on) { if (!Fixed && Metric != on) { Metric = on; Save(); } }
    public static void SetMetricSpeed(bool on) { if (!Fixed && MetricSpeed != on) { MetricSpeed = on; Save(); } }
    public static void SetCompactLabels(bool on) { if (CompactLabels != on) { CompactLabels = on; Save(); } }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllLines(File_,
            [
                "level=" + (Metric ? "m" : "ft"),
                "speed=" + (MetricSpeed ? "kmh" : "kt"),
                "compact=" + (CompactLabels ? "on" : "off"),
            ]);
        }
        catch (Exception) { }
        Changed?.Invoke();
        MMI.RequestRedraw();
    }
}
