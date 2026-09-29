using System.Text.RegularExpressions;

namespace CiscoSim.Engine;

public sealed class CheckResult
{
    public bool Ok;
    public string Message;
    public static CheckResult Pass() => new() { Ok = true };
    public static CheckResult Fail(string m) => new() { Ok = false, Message = m };
}

/// <summary>レッスンの 1 手順(課題・模範解答・採点・解説)。</summary>
public sealed class LessonStep
{
    public string Instruction;
    /// <summary>模範解答。各行「機器名: コマンド」、「!」で始まる行は画面操作(障害の注入など)。</summary>
    public string Answer;
    public Func<LabContext, CheckResult> Check;
    public string Explanation;
    public string Hint;
    /// <summary>この手順で主に使う機器(コンソールを開く)。</summary>
    public string Device;
    /// <summary>合格したときに見てほしい画面(TOPO / EVENTS / PACKET)。</summary>
    public string Panel;
}

public sealed class Lesson
{
    public string Id, Title, Intro, Note;
    /// <summary>レッスンを途中から始めるための準備(障害の注入など)。模範解答と同じ書式。</summary>
    public string Prepare;
    public List<LessonStep> Steps = new();
}

public sealed class Course
{
    public string Id, Title, Summary;
    public List<Lesson> Lessons = new();
}

/// <summary>
/// 学習コース。架空の大企業ネットワーク(本社キャンパス・DC・インターネット境界・支店 2 拠点)を題材に、
/// 基本操作から L2/L3、OSPF、BGP、NX-OS(vPC)、ASA、総合トラブルシューティングまでを順に学ぶ。
/// </summary>
public static partial class Curriculum
{
    public static List<Course> All { get; } = Build();
    public static IEnumerable<Lesson> AllLessons => All.SelectMany(c => c.Lessons);

    static List<Course> Build() => new()
    {
        new Course { Id = "C1", Title = "1. はじめての Cisco IOS XE", Summary = "コンソールでの操作、モード、show コマンド、設定の保存、SSH。", Lessons = { L01(), L02(), L03(), L04() } },
        new Course { Id = "C2", Title = "2. L2 スイッチング", Summary = "VLAN、トランク、スパニングツリー、EtherChannel、BPDU ガード。", Lessons = { L05(), L06(), L07(), L08(), L09() } },
        new Course { Id = "C3", Title = "3. ゲートウェイと IP サービス", Summary = "SVI と HSRP、DHCP リレー、静的経路と IP SLA。", Lessons = { L10(), L11(), L12() } },
        new Course { Id = "C4", Title = "4. OSPF", Summary = "隣接関係、トラブル、エリアと集約、デフォルト経路。", Lessons = { L13(), L14(), L15(), L16() } },
        new Course { Id = "C5", Title = "5. WAN と BGP", Summary = "閉域網(IP-VPN)との eBGP、経路制御、トラブル。", Lessons = { L17(), L18(), L19() } },
        new Course { Id = "C6", Title = "6. データセンター(NX-OS)", Summary = "NX-OS の基本、vPC、DC の OSPF と HSRP。", Lessons = { L20(), L21(), L22() } },
        new Course { Id = "C7", Title = "7. インターネット境界(ASA)", Summary = "セキュリティ・レベル、NAT、ACL と packet-tracer。", Lessons = { L23(), L24(), L25() } },
        new Course { Id = "C8", Title = "8. 総合トラブルシューティング", Summary = "症状から原因を切り分けて直す。", Lessons = { L26(), L27(), L28() } },
    };

    // ===================== 手順の作成と採点の道具 =====================
    static LessonStep Step(string device, string instruction, string answer, Func<LabContext, CheckResult> check, string explanation, string hint = null, string panel = null) =>
        new() { Device = device, Instruction = instruction, Answer = answer, Check = check, Explanation = explanation, Hint = hint, Panel = panel };

    static CheckResult Ok(bool ok, string failMessage) => ok ? CheckResult.Pass() : CheckResult.Fail(failMessage);

    /// <summary>その機器でコマンドを実行したか(省略形は省略なしの形に直して比べる)。</summary>
    public static bool Ran(this LabContext c, string device, string pattern) =>
        c.Journal.Any(j => j.Dev?.Name == device && j.Canon != null && Regex.IsMatch(j.Canon, pattern, RegexOptions.IgnoreCase));

    /// <summary>最後に実行したものの中に、そのコマンドの出力が含まれるか。</summary>
    public static bool Saw(this LabContext c, string device, string pattern, string outputPattern) =>
        c.Journal.Any(j => j.Dev?.Name == device && j.Canon != null && Regex.IsMatch(j.Canon, pattern, RegexOptions.IgnoreCase) && Regex.IsMatch(j.Output ?? "", outputPattern, RegexOptions.IgnoreCase));

    static IosSession Term(LabContext c, string device) => c.HasConsole(c[device]) ? c.Console(c[device]).Root as IosSession : null;
    static string ModeOf(LabContext c, string device) => Term(c, device)?.Mode;
    static Iface If(LabContext c, string device, string name) => c[device].Find(name);
    static (Ip? Ip, Ip? Mask, Ip? Gw) HostIp(LabContext c, string host) => Network.HostAddr(c[host]);

    /// <summary>ping(Windows のホスト)が通るか。1 発目の ARP 待ちを考えて 2 発試す。</summary>
    static bool Reach(LabContext c, string from, string dst) => c.Net.Probe(c[from], new PingOpts { Dst = Ip.Parse(dst), Count = 1 });
}
