using System.Runtime.InteropServices;

namespace CiscoSim.App;

/// <summary>
/// 画面確認用の自動ツアー(起動引数 --tour 出力フォルダ)。代表的な操作を順に実行し、各場面を PNG に保存して終了する。
/// </summary>
static class Tour
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    public static void Capture(Form f, string path)
    {
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(f.Handle, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    public static async Task Run(MainForm f, string dir)
    {
        async Task Shot(string name, int wait = 700)
        {
            await Task.Delay(wait);
            Application.DoEvents();
            Capture(f, Path.Combine(dir, name + ".png"));
        }
        try
        {
            f.WindowState = FormWindowState.Normal;
            f.Bounds = new Rectangle(10, 10, 1680, 1000);
            f.TourSelectLesson("L01");
            await Shot("01_起動直後_構成図とレッスン", 1200);

            // コンソールの基本操作(レッスン 1)と ? のヘルプ
            f.TourRunLessonAnswers(0, 2);
            f.TourHelp("HQ-ACC-01", "show ip ");
            f.TourRun("HQ-ACC-01: sh ip int br");
            await Shot("02_IOSXE_コンソールとヘルプ");

            // --More-- で止まる長い出力
            f.TourRun("HQ-DIST-01: show running-config");
            await Shot("03_長い出力の--More--");
            f.TourRun("HQ-DIST-01: terminal length 0");

            // STP: 上りのケーブルを抜く
            f.TourSelectLesson("L07");
            f.TourRun("HQ-ACC-01: show spanning-tree vlan 10");
            f.TourRun("!CUT HQ-ACC-01 TenGigabitEthernet1/1/1");
            f.TourRun("HQ-ACC-01: show spanning-tree vlan 10");
            await Shot("04_STP_ケーブル断と切り替え");
            f.TourRun("!RESTORE HQ-ACC-01 TenGigabitEthernet1/1/1");

            // パケットの旅(PC → インターネット)
            f.TourRun("PC-SALES-01: tracert -d 192.0.2.100");
            await Shot("05_PCからtracert_構成図に経路");
            f.TourShow("PACKET");
            await Shot("06_パケットの旅");

            // HSRP の切り替え
            f.TourSelectLesson("L10");
            f.TourRun("!POWER HQ-DIST-01 off");
            f.TourRun("HQ-DIST-02: show standby brief");
            f.TourShow("EVENTS");
            await Shot("07_いま起きたこと_HSRP切り替え");
            f.TourRun("!POWER HQ-DIST-01 on");

            // NX-OS と vPC
            f.TourSelectLesson("L21");
            f.TourRun("DC-NX-01: show vpc");
            await Shot("08_NXOS_show_vpc");
            f.TourRun("!CUT DC-NX-01 Ethernet1/53");
            f.TourRun("!CUT DC-NX-01 Ethernet1/54");
            f.TourRun("DC-NX-02: show vpc brief");
            await Shot("09_vPC_ピアリンク断");
            f.TourRun("!RESTORE DC-NX-01 Ethernet1/53");
            f.TourRun("!RESTORE DC-NX-01 Ethernet1/54");

            // ASA
            f.TourSelectLesson("L25");
            f.TourRun("HQ-FW-01: packet-tracer input outside tcp 192.0.2.100 40000 203.0.113.10 80");
            await Shot("10_ASA_packet-tracer");
            f.TourSelectLesson("L24");
            f.TourRun("PC-SALES-01: ping 192.0.2.100");
            f.TourRun("HQ-FW-01: show xlate");
            f.TourRun("HQ-FW-01: show nat detail");
            await Shot("11_ASA_NATとxlate");

            // Windows の DHCP(APIPA)
            f.TourSelectLesson("L26");
            f.TourRunLessonAnswers(0, 2);
            await Shot("12_トラブル_DHCPが取れない");

            // BGP
            f.TourSelectLesson("L17");
            f.TourRun("HQ-WAN-01: show ip bgp summary");
            f.TourRun("HQ-WAN-01: show ip bgp");
            await Shot("13_BGP");

            f.TourShow("DEVICES");
            await Shot("14_機器一覧");
            f.TourShow("REF");
            await Shot("15_リファレンス");
            f.TourSelectLesson("L20");
            f.TourShowNote();
            f.TourShow("NET");
            f.TourRun("DC-NX-01: configure terminal");
            f.TourRun("DC-NX-01: router bgp 65000");
            f.TourRun("DC-NX-01: end");
            await Shot("16_NXOS_featureとエラー表示");
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(dir, "tour_error.txt"), ex.ToString());
        }
        f.Close();
    }
}
