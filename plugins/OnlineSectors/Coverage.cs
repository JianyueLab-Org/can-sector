using System.Globalization;
using vatsys;

namespace OnlineSectors;

/// <summary>在线管制员及其所在的扇区。</summary>
internal sealed class Holder
{
    public string Key = "", Callsign = "";
    public List<SectorsVolumes.Sector> Seats = [];
    public string Frequency => Seats.Count == 0 ? "" : Coverage.Frequency(Seats[0]);
}

/// <summary>
/// 配置包各扇区由谁覆盖。管制员坐在他所挂频率对应的扇区（199.998 不算），也坐在与登录呼号同名的扇区；
/// 没人坐的扇区归上级扇区（把它列为下属扇区的那个）的持有者，即配置包的接管顺序。
/// 上级同属一个进近、再往上却归不同区域分扇的，在 OnlineSectors.txt 写 takeover=席位:依次接管的席位，代替上级扇区。
/// </summary>
internal static class Coverage
{
    private const int NoFrequencyKhz = 199998;
    private static Dictionary<string, string[]> takeover = [];

    /// <param name="options">配置包目录的 OnlineSectors.txt。</param>
    public static void LoadTakeover(string options)
    {
        takeover = [];
        if (!File.Exists(options)) return;
        foreach (var line in File.ReadAllLines(options).Select(l => l.Replace(" ", "")).Where(l => l.StartsWith("takeover=", StringComparison.Ordinal)))
            if (line["takeover=".Length..].Split(':') is [var seat, var order])
                takeover[Key(seat)] = order.Split(',').Select(Key).ToArray();
    }

    /// <summary>呼号比较时不计接替用的多余下划线：ZBAA__CTR = ZBAA_CTR。</summary>
    public static string Key(string? callsign) =>
        string.Join("_", (callsign ?? "").ToUpperInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>各种频率写法（Hz、kHz、FSD 的 25900）统一成 kHz；不可用时 0。</summary>
    public static int Khz(long f)
    {
        if (f >= 100000000) f /= 1000;
        else if (f is >= 10000 and < 100000) f += 100000;
        return f is >= 108000 and < 200000 && f != NoFrequencyKhz ? (int)f : 0;
    }

    public static IReadOnlyList<SectorsVolumes.Sector> Sectors => SectorsVolumes.Sectors.Where(s => !s.IsDummy).ToList();

    /// <summary>连线时本机的呼号键，否则 null。</summary>
    public static string? Me() => Network.IsConnected && Network.Me.Callsign is { Length: > 0 } cs ? Key(cs) : null;

    private static IEnumerable<SectorsVolumes.Sector> SeatsFor(string callsign, IEnumerable<int> frequencies, IReadOnlyList<SectorsVolumes.Sector> all)
    {
        string key = Key(callsign), prefix = key.Split('_')[0];
        var seats = new List<SectorsVolumes.Sector>();
        foreach (int khz in frequencies.Select(f => Khz(f)).Where(f => f > 0).Distinct())
        {
            var same = all.Where(s => Khz(s.Frequency) == khz).ToList();
            // 几个扇区共用一个频率：优先同呼号，再优先同机场前缀
            var preferred = same.Where(s => Key(s.Callsign) == key).ToList();
            if (preferred.Count == 0) preferred = same.Where(s => Key(s.Callsign).Split('_')[0] == prefix).ToList();
            seats.AddRange(preferred.Count > 0 ? preferred : same);
        }
        seats.AddRange(all.Where(s => Key(s.Callsign) == key));
        return seats.Distinct();
    }

    /// <summary>坐在本配置包扇区上的在线管制员，按呼号键。</summary>
    public static Dictionary<string, Holder> Holders()
    {
        var holders = new Dictionary<string, Holder>();
        var all = Sectors;
        void Add(string? callsign, IEnumerable<int>? freqs)
        {
            if (string.IsNullOrEmpty(callsign)) return;
            var seats = SeatsFor(callsign, freqs ?? [], all).ToList();
            if (seats.Count == 0) return;
            string key = Key(callsign);
            if (!holders.TryGetValue(key, out var h)) holders[key] = h = new Holder { Key = key, Callsign = callsign };
            h.Seats.AddRange(seats.Except(h.Seats));
        }
        try
        {
            foreach (var atc in Network.GetOnlineATCs.Where(a => a.IsRealATC)) Add(atc.Callsign, atc.Frequencies);
            if (Me() != null) Add(Network.Me.Callsign, Network.Me.Frequencies);
        }
        catch (Exception) { }
        return holders;
    }

    /// <summary>扇区 → 持有者的呼号键；没人覆盖时为 null。</summary>
    public static Dictionary<SectorsVolumes.Sector, string?> Owners(IDictionary<string, Holder> holders)
    {
        var sectors = Sectors;
        var seated = new Dictionary<SectorsVolumes.Sector, string>();
        // 与扇区同呼号的优先于只是挂了它频率的（如 ZSSS_CTR 兼挂 132.400）；都只挂频率时按呼号排，各客户端结果一致
        foreach (var h in holders.Values)
            foreach (var s in h.Seats.Where(s => Key(s.Callsign) == h.Key))
                seated.TryAdd(s, h.Key);
        foreach (var h in holders.Values.OrderBy(h => h.Key, StringComparer.Ordinal))
            foreach (var s in h.Seats)
                seated.TryAdd(s, h.Key);
        var parent = new Dictionary<SectorsVolumes.Sector, SectorsVolumes.Sector>();
        foreach (var s in sectors)
            foreach (var child in s.SubSectors)
                if (child != s) parent.TryAdd(child, s);
        var owners = new Dictionary<SectorsVolumes.Sector, string?>();
        string? Seated(string callsign) => sectors.Where(s => Key(s.Callsign) == callsign).Select(s => seated.GetValueOrDefault(s)).FirstOrDefault(o => o != null);
        foreach (var s in sectors)
        {
            var seen = new HashSet<SectorsVolumes.Sector>();
            string? owner = null;
            for (var cur = s; seen.Add(cur);)
            {
                if (seated.TryGetValue(cur, out var o)) { owner = o; break; }
                if (takeover.TryGetValue(Key(cur.Callsign), out var order))
                {
                    owner = order.Select(Seated).FirstOrDefault(o => o != null);
                    break;
                }
                if (!parent.TryGetValue(cur, out var up)) break;
                cur = up;
            }
            owners[s] = owner;
        }
        return owners;
    }

    public static string Frequency(SectorsVolumes.Sector s)
    {
        int k = Khz(s.Frequency);
        return k == 0 ? "" : (k / 1000.0).ToString("0.000", CultureInfo.InvariantCulture);
    }

    /// <summary>进近、塔台画在区域上面。</summary>
    public static int Layer(SectorsVolumes.Sector s)
    {
        string k = Key(s.Callsign);
        return k.EndsWith("_CTR", StringComparison.Ordinal) || k.EndsWith("_FSS", StringComparison.Ordinal) ? 0
            : k.EndsWith("_TWR", StringComparison.Ordinal) ? 2 : 1;
    }
}
