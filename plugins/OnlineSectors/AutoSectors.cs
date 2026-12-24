using vatsys;

namespace OnlineSectors;

/// <summary>
/// 自动激活扇区：连线后管辖扇区按在线管制员和接管顺序（<see cref="Coverage"/>）算，不再照搬所选席位的全部扇区。
/// 如用 ZSSS_CTR 席位登录 ZSSS_W_CTR 只管 SHW；管 ZSSS_CTR 时 ZSSS_W_CTR 上线则让出 SHW，下线再收回。
/// 只在算出的扇区变化时改动增减的部分，其间在“扇区…”窗口里手动加减的保留。观察员和呼号、频率都对不上扇区的不动。
/// </summary>
internal static class AutoSectors
{
    /// <summary>上次算出的本席扇区；null 为刚连线或刚换席位，要整个重设。</summary>
    private static HashSet<SectorsVolumes.Sector>? last;

    public static void Reset() => last = null;

    public static void Update()
    {
        if (!Network.IsConnected || !Network.IsRealATC || Coverage.Me() is not { } me) return;
        var holders = Coverage.Holders();
        if (!holders.ContainsKey(me)) return;
        var mine = Coverage.Owners(holders).Where(p => p.Value == me).Select(p => p.Key).ToHashSet();
        if (last != null && last.SetEquals(mine)) return;
        var held = MMI.SectorsControlled.Where(s => !s.IsDummy).ToList();
        var next = last == null ? mine.ToList()
            : held.Where(s => mine.Contains(s) || !last.Contains(s)).Union(mine.Except(last)).ToList();
        last = mine;
        if (!held.ToHashSet().SetEquals(next)) MMI.SetControlledSectors(next);
    }
}
