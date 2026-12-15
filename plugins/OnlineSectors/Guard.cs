using vatsys;

namespace OnlineSectors;

/// <summary>
/// GUARD：连线后在 VSCS 里加入 121.500，只接收、不发射。
/// 手动关掉后本次连线不再加回。设置 → 监听 121.5 GUARD 可以关闭，开关存在客户端数据目录 OnlineSectors\guard.txt。
/// </summary>
internal static class Guard
{
    private const string Name = "GUARD", Mhz = "121.500";
    private const uint Hz = 121500000;
    private static string File_ => Path.Combine(Helpers.GetClientDataFolder(), "OnlineSectors", "guard.txt");
    private static VSCSFrequency? added;
    private static bool dismissed;

    public static bool Enabled { get; private set; } = true;

    public static void Load()
    {
        try { Enabled = !File.Exists(File_) || File.ReadAllText(File_).Trim() != "off"; } catch (Exception) { }
    }

    public static void SetEnabled(bool on)
    {
        Enabled = on;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, on ? "on" : "off");
        }
        catch (Exception) { }
        if (on) Update();
        else if (added != null)
        {
            Audio.RemoveFrequency(added);
            added = null;
        }
    }

    /// <summary>新的连线：上次关掉的 GUARD 也加回。</summary>
    public static void Reset()
    {
        added = null;
        dismissed = false;
    }

    public static void Update()
    {
        if (!Enabled || !Network.IsConnected) return;
        var list = Audio.VSCSFrequencies.Where(f => f != null && f != VSCSFrequency.None).ToList();
        if (added != null && !list.Contains(added)) { added = null; dismissed = true; return; }   // 手动关掉
        if (dismissed || added != null || list.Any(f => f.Frequency == Hz)) return;
        if (!Audio.TryLoadFrequency(Name, Mhz, out var error))
        {
            Errors.Add(new Exception(error), "GUARD 121.5");
            dismissed = true;
            return;
        }
        added = Audio.VSCSFrequencies.FirstOrDefault(f => f.Name == Name);
        if (added == null) return;
        added.Transmit = false;
        added.Receive = true;
    }
}
