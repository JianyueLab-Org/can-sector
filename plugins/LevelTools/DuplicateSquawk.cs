using Avalonia.Threading;
using vatsys;
using vatsys.Plugin;

namespace LevelTools;

/// <summary>
/// 应答机重号：每 3 秒把各有效计划的指配离散编码互相比对，并和其他航空器实际应答的编码比对。
/// 重号时两架飞机的 LEVELTOOLS_DUPE 项显示 “DUP 2345”（警告色）；其中有本席管制的，或无人管制且未关联航迹（放行阶段）的，
/// 错误窗口提示一次两个呼号。非离散码和 1000、1200、2000、7000、7500/7501、7600/7601、7700/7701 不比对。
/// </summary>
internal static class DuplicateSquawk
{
    public const string ItemType = "LEVELTOOLS_DUPE";
    private static readonly int[] Special = new[] { "1000", "1200", "2000", "7000", "7500", "7501", "7600", "7601", "7700", "7701" }
        .Select(s => Convert.ToInt32(s, 8)).ToArray();
    private static volatile Dictionary<string, string> clashes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> told = new(StringComparer.Ordinal);
    private static DispatcherTimer? timer;

    public static void Start()
    {
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => Scan();
        timer.Start();
    }

    public static void Stop() => timer?.Stop();

    private static bool Usable(int code) => code > 0 && !Special.Contains(code) && SquawkAssignment.IsCodeDiscrete(code);

    private static bool Live(FDP2.FDR f) =>
        f.Callsign != null && f.State != FDP2.FDR.FDRStates.STATE_FINISHED && f.State != FDP2.FDR.FDRStates.STATE_INACTIVE;

    private static string Show(int code) => Convert.ToString(code, 8).PadLeft(4, '0');

    private static void Scan()
    {
        try
        {
            var plans = FDP2.GetFDRs.Where(Live).Where(f => Usable(f.AssignedSSRCode)).ToList();
            var byCode = new Dictionary<int, List<string>>();
            foreach (var f in plans)
            {
                if (!byCode.TryGetValue(f.AssignedSSRCode, out var list)) byCode[f.AssignedSSRCode] = list = [];
                if (!list.Contains(f.Callsign, StringComparer.OrdinalIgnoreCase)) list.Add(f.Callsign);
            }
            foreach (var pilot in Network.GetOnlinePilots)
            {
                if (pilot?.Callsign == null || !Usable(pilot.TransponderCode)) continue;
                if (byCode.TryGetValue(pilot.TransponderCode, out var list) && !list.Contains(pilot.Callsign, StringComparer.OrdinalIgnoreCase))
                    list.Add(pilot.Callsign);
            }
            var byCallsign = plans.GroupBy(f => f.Callsign, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (codeValue, callsigns) in byCode.Where(p => p.Value.Count > 1))
            {
                string code = Show(codeValue);
                foreach (var cs in callsigns) next[cs] = code;
                string key = code + ":" + string.Join(",", callsigns.Order(StringComparer.OrdinalIgnoreCase));
                keys.Add(key);
                bool mine = callsigns.Any(cs => byCallsign.TryGetValue(cs, out var f) &&
                    (f.IsTrackedByMe || f.ControllingSector == null && f.CoupledTrack == null));
                if (mine && told.Add(key))
                    Errors.Add(new Exception($"应答机 {code} 重复：{string.Join("、", callsigns)}"), "应答机重号");
            }
            told.IntersectWith(keys);   // 重号消失后再出现会再提示
            bool changed = next.Count != clashes.Count || next.Any(p => !clashes.TryGetValue(p.Key, out var c) || c != p.Value);
            clashes = next;
            if (changed) MMI.RequestRedraw();
        }
        catch (Exception) { }
    }

    public static CustomLabelItem? LabelItem(FDP2.FDR? fdr, RDP.RadarTrack? rt)
    {
        string? cs = fdr?.Callsign ?? rt?.ActualAircraft?.Callsign;
        if (cs == null || !clashes.TryGetValue(cs, out var code)) return null;
        return new CustomLabelItem { Type = ItemType, Text = " DUP " + code, ForeColourIdentity = Colours.Identities.Warning };
    }
}
