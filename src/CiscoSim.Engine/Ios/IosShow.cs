using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

/// <summary>IOS XE の show コマンドの出力。</summary>
public static partial class IosShow
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ======================= 時間の表記 =======================
    /// <summary>uptime: 3 weeks, 1 day, 19 hours, 18 minutes</summary>
    public static string Uptime(TimeSpan t)
    {
        var parts = new List<string>();
        int weeks = t.Days / 7, days = t.Days % 7;
        if (t.Days / 365 > 0) { parts.Add($"{t.Days / 365} year{(t.Days / 365 == 1 ? "" : "s")}"); weeks = t.Days % 365 / 7; days = t.Days % 365 % 7; }
        if (weeks > 0) parts.Add($"{weeks} week{(weeks == 1 ? "" : "s")}");
        if (days > 0) parts.Add($"{days} day{(days == 1 ? "" : "s")}");
        if (t.Hours > 0) parts.Add($"{t.Hours} hour{(t.Hours == 1 ? "" : "s")}");
        parts.Add($"{t.Minutes} minute{(t.Minutes == 1 ? "" : "s")}");
        return string.Join(", ", parts);
    }

    /// <summary>経路・隣接の経過時間: 00:12:03 / 1d02h / 2w3d</summary>
    public static string Age(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours < 24) return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";
        if (t.TotalDays < 7) return $"{t.Days}d{t.Hours:D2}h";
        return $"{t.Days / 7}w{t.Days % 7}d";
    }

    static string Pad(string s, int w) => (s ??= "").Length >= w ? s + " " : s.PadRight(w);
    static string RPad(object s, int w) => (s?.ToString() ?? "").PadLeft(w);

    static Network N(CmdCtx c) => c.Net;

    public static string ImageLine(Device d)
    {
        var p = d.P;
        if (p.Image.StartsWith("CAT9K"))
            return $"Catalyst L3 Switch Software ({p.Image}), Version {p.SwVersion}, RELEASE SOFTWARE (fc3)";
        return $"c8000be Software (X86_64_LINUX_IOSD-UNIVERSALK9-M), Version {p.SwVersion}, RELEASE SOFTWARE (fc3)";
    }

    // ======================= show version =======================
    public static void Version(CmdCtx c)
    {
        var d = c.Dev; var p = d.P;
        var now = c.Net.Now;
        var sb = new StringBuilder();
        sb.Append($"Cisco IOS XE Software, Version {p.SwLabel}\n");
        if (p.Image.StartsWith("CAT9K"))
            sb.Append($"Cisco IOS Software [IOSXE], Catalyst L3 Switch Software ({p.Image}), Version {p.SwVersion}, RELEASE SOFTWARE (fc3)\n");
        else if (p.Pid.StartsWith("ASR"))
            sb.Append($"Cisco IOS Software [IOSXE], ASR1000 Software (X86_64_LINUX_IOSD-UNIVERSALK9-M), Version {p.SwVersion}, RELEASE SOFTWARE (fc3)\n");
        else
            sb.Append($"Cisco IOS Software [IOSXE], c8000be Software (X86_64_LINUX_IOSD-UNIVERSALK9-M), Version {p.SwVersion}, RELEASE SOFTWARE (fc3)\n");
        sb.Append("Technical Support: http://www.cisco.com/techsupport\nCopyright (c) 1986-2025 by Cisco Systems, Inc.\nCompiled Thu 10-Jul-25 04:12 by mcpre\n\n\n");
        sb.Append("Cisco IOS-XE software, Copyright (c) 2005-2025 by cisco Systems, Inc.\nAll rights reserved.  Certain components of Cisco IOS-XE software are\nlicensed under the GNU General Public License (\"GPL\") Version 2.0.  The\nsoftware code licensed under GPL Version 2.0 is free software that comes\nwith ABSOLUTELY NO WARRANTY.  You can redistribute and/or modify such\nGPL code under the terms of GPL Version 2.0.  For more details, see the\ndocumentation or \"License Notice\" file accompanying the IOS-XE software,\nor the applicable URL provided on the flyer accompanying the IOS-XE\nsoftware.\n\n\n");
        if (p.IsSwitch) sb.Append($"ROM: IOS-XE ROMMON\nBOOTLDR: System Bootstrap, Version {p.RomVersion}, RELEASE SOFTWARE (P)\n\n");
        else sb.Append($"ROM: {p.RomVersion}\n\n");
        var up = now - d.BootTime;
        sb.Append($"{d.Hostname} uptime is {Uptime(up)}\n");
        sb.Append($"Uptime for this control processor is {Uptime(up + TimeSpan.FromMinutes(3))}\n");
        sb.Append($"System returned to ROM by {d.LastReloadReason}\n");
        sb.Append($"System image file is \"{p.SysImage}\"\n");
        sb.Append($"Last reload reason: {d.LastReloadReason}\n\n\n\n");
        sb.Append("This product contains cryptographic features and is subject to United\nStates and local country laws governing import, export, transfer and\nuse. Delivery of Cisco cryptographic products does not imply\nthird-party authority to import, export, distribute or use encryption.\nImporters, exporters, distributors and users are responsible for\ncompliance with U.S. and local country laws. By using this product you\nagree to comply with applicable laws and regulations. If you are unable\nto comply with U.S. and local laws, return this product immediately.\n\nA summary of U.S. laws governing Cisco cryptographic products may be found at:\nhttp://www.cisco.com/wwl/export/crypto/tool/stqrg.html\n\nIf you require further assistance please contact us by sending email to\nexport@cisco.com.\n\n\n");
        if (p.IsSwitch)
        {
            bool adv = p.LicenseLevel == "network-advantage";
            sb.Append("Technology Package License Information: \n\n------------------------------------------------------------------------------\nTechnology-package                                     Technology-package\nCurrent                        Type                       Next reboot  \n------------------------------------------------------------------------------\n");
            sb.Append($"{Pad(p.LicenseLevel, 20)}\tSmart License                 \t {p.LicenseLevel}   \n");
            sb.Append($"{Pad(adv ? "dna-advantage" : "dna-essentials", 20)}\tSubscription Smart License    \t {(adv ? "dna-advantage" : "dna-essentials")}                 \n");
            sb.Append("AIR License Level: AIR DNA Advantage\nNext reload AIR license Level: AIR DNA Advantage\n\n\nSmart Licensing Status: Registration Not Applicable/Not Applicable\n\n");
        }
        else
        {
            sb.Append("Technology Package License Information:\n\n-----------------------------------------------------------------\nTechnology    Type     Technology-package      Technology-package\n                       Current                 Next Reboot\n-----------------------------------------------------------------\n");
            sb.Append("Smart License Perpetual network-advantage     network-advantage\nSmart License Subscription dna-advantage      dna-advantage\n\nThe current crypto throughput level is 250000 kbps\n\n\nSmart Licensing Status: Registration Not Applicable/Not Applicable\n\n");
        }
        sb.Append(p.Cpu).Append('\n');
        sb.Append($"Processor board ID {d.Serial}\n");
        if (!p.IsSwitch) sb.Append("Router operating mode: Autonomous\n");
        var counts = d.Physical.Where(i => i.Kind == IfKind.Physical).GroupBy(i => i.Type).Select(g => (g.Key, g.Count()));
        if (p.IsSwitch) sb.Append($"{d.Live.Count(i => i.Kind == IfKind.Svi)} Virtual Ethernet interface{(d.Live.Count(i => i.Kind == IfKind.Svi) == 1 ? "" : "s")}\n");
        foreach (var (t, n) in counts)
        {
            var label = t.Full switch
            {
                "GigabitEthernet" => "Gigabit Ethernet",
                "TenGigabitEthernet" => "Ten Gigabit Ethernet",
                "TwentyFiveGigE" => "TwentyFive Gigabit Ethernet",
                "HundredGigE" => "Hundred Gigabit Ethernet",
                "FortyGigabitEthernet" => "Forty Gigabit Ethernet",
                _ => t.Full
            };
            int extra = t == IfTypes.IosGi && d.Ifaces.Any(i => i.Spec?.Mgmt == true && i.Type == t) ? 1 : 0;
            sb.Append($"{n + extra} {label} interfaces\n");
        }
        sb.Append(p.IsSwitch ? "2048K bytes of non-volatile configuration memory.\n8388608K bytes of physical memory.\n1638400K bytes of Crash Files at crashinfo:.\n11264000K bytes of Flash at flash:.\n" : "32768K bytes of non-volatile configuration memory.\n8388608K bytes of physical memory.\n7090175K bytes of flash memory at bootflash:.\n");
        if (p.IsSwitch)
        {
            sb.Append($"\nBase Ethernet MAC Address          : {d.BaseMac.ToColon()}\n");
            sb.Append($"Motherboard Assembly Number        : 73-19406-03C\n");
            sb.Append($"Motherboard Serial Number          : {d.Serial.Replace(p.SerialPrefix, "FOC")}\n");
            sb.Append($"Model Revision Number              : A0\n");
            sb.Append($"Motherboard Revision Number        : 07\n");
            sb.Append($"Model Number                       : {p.Pid}\n");
            sb.Append($"System Serial Number               : {d.Serial}\n");
            sb.Append($"CLEI Code Number                   : INM2900ARB\n\n\n");
            sb.Append("Switch Ports Model              SW Version        SW Image              Mode   \n------ ----- -----              ----------        ----------            ----   \n");
            sb.Append($"*    1 {d.Physical.Count(i => i.Kind == IfKind.Physical),-5} {Pad(p.Pid, 18)} {Pad(p.SwLabel, 17)} {Pad(p.Image, 21)} INSTALL\n\n\n");
            sb.Append("Configuration register is 0x102\n\n");
        }
        else sb.Append("\nConfiguration register is 0x2102\n\n");
        c.W(sb.ToString());
    }

    public static void RunIf(CmdCtx c)
    {
        var i = IosCli.IfOf(c.Dev, c.A.If("if"));
        if (i == null) { c.Wl("                              ^\n% Invalid input detected at '^' marker."); return; }
        var body = new StringBuilder("!\n");
        body.Append("interface ").Append(i.Name).Append('\n');
        foreach (var l in IosRun.IfaceLines(i)) body.Append(' ').Append(l).Append('\n');
        body.Append("end\n");
        c.W($"Building configuration...\n\nCurrent configuration : {Encoding.ASCII.GetByteCount(body.ToString())} bytes\n{body}\n");
    }

    public static void Startup(CmdCtx c)
    {
        var s = c.Dev.StartupText;
        if (s == null) { c.Wl("startup-config is not present"); return; }
        c.W($"Using {Encoding.ASCII.GetByteCount(s)} out of 2097152 bytes\n{s}\n");
    }
}
