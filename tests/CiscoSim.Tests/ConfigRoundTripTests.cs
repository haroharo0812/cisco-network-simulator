using System.Text.RegularExpressions;
using CiscoSim.Engine;

namespace CiscoSim.Tests;

/// <summary>
/// 設定の往復: 初期設定を読み込んだ機器で running-config を表示 → 保存 → 再起動 → もう一度表示、が一致すること。
/// 表示の書式と読み込みの解析が食い違っていると、再起動で設定が壊れるので、それを検出する。
/// </summary>
public class ConfigRoundTripTests
{
    public static IEnumerable<object[]> NetworkDevices =>
        new LabContext().Net.Devices.Where(d => !d.IsHost && !d.Hidden).Select(d => new object[] { d.Name });

    static string Render(Device d) => d.Os switch
    {
        Os.NxOs => NxRun.Render(d, forStartup: true),
        Os.Asa => AsaRun.Render(d, forStartup: true),
        _ => IosRun.Render(d, forStartup: true)
    };

    // 時刻や checksum など、再起動で変わってよい行は比べない
    static string Normalize(string s) => string.Join("\n", s.Replace("\r", "").Split('\n')
        .Where(l => !Regex.IsMatch(l, @"^(! (Last configuration change|NVRAM config last updated)|!Running configuration last done|!Time:|!Startup config saved|Cryptochecksum|: Serial|: Hardware)")));

    [Theory]
    [MemberData(nameof(NetworkDevices))]
    public void StartupConfigLoadsWithoutErrors(string name)
    {
        var lab = new LabContext();
        Assert.False(lab.Net.StartupErrors.ContainsKey(lab[name]), lab.Net.StartupErrors.GetValueOrDefault(lab[name]));
    }

    [Theory]
    [MemberData(nameof(NetworkDevices))]
    public void RenderReloadRenderIsStable(string name)
    {
        var lab = new LabContext();
        var d = lab[name];
        var before = Render(d);
        d.StartupText = before;
        lab.Net.Reload(d, "Reload Command");
        Assert.False(lab.Net.StartupErrors.TryGetValue(d, out var err) && err.Length > 0, $"{name} の startup-config の読み込みでエラー:\n{err}");
        var after = Render(d);
        Assert.Equal(Normalize(before), Normalize(after));
    }
}
