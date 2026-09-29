using CiscoSim.Engine;

namespace CiscoSim.Tests;

/// <summary>CLI の挙動(省略形・エラー表示・ヘルプ・補完・モード・保存と再起動)。IOS XE / NX-OS / ASA / Windows。</summary>
public class CliTests
{
    static (LabContext Lab, Func<string, string> Run) On(string dev)
    {
        var lab = new LabContext();
        return (lab, cmd => lab.Run(dev, cmd));
    }

    // ======================= IOS XE =======================
    [Fact]
    public void IosAbbreviationIsExpanded()
    {
        var (lab, run) = On("HQ-DIST-01");
        var o = run("sh ip int br");
        Assert.Contains("Interface", o);
        Assert.Contains("Vlan10", o);
        Assert.Equal("show ip interface brief", lab.Journal.Last().Canon);
    }

    [Fact]
    public void IosAmbiguousAndInvalidAndIncomplete()
    {
        var (_, run) = On("HQ-DIST-01");
        Assert.Equal("% Ambiguous command:  \"sh c\"\n", run("sh c"));
        var inv = run("show ip interfacx brief");
        Assert.Contains("% Invalid input detected at '^' marker.", inv);
        // ^ は間違えた最初の文字の位置(プロンプト「HQ-DIST-01#」11 文字 + "show ip interfac" 16 文字)
        Assert.Equal(new string(' ', 11 + 16) + "^", inv.Split('\n')[0]);
        Assert.Contains("% Incomplete command.", run("show ip"));
    }

    [Fact]
    public void IosUnknownWordIsTreatedAsHostName()
    {
        var (_, run) = On("HQ-CORE-01");
        var o = run("foo");
        Assert.Contains("% Unknown command or computer name, or unable to find computer address", o);
    }

    [Fact]
    public void IosHelpListsKeywordsWithDescriptions()
    {
        var (lab, _) = On("HQ-DIST-01");
        var line = lab.Console(lab["HQ-DIST-01"]);
        var h = line.Help("show ip ");
        Assert.Contains("interface", h);
        Assert.Contains("route", h);
        var partial = line.Help("show ip ro");
        Assert.Contains("route", partial);
        Assert.DoesNotContain("interface", partial);
    }

    [Fact]
    public void IosTabCompletes()
    {
        var (lab, _) = On("HQ-DIST-01");
        var line = lab.Console(lab["HQ-DIST-01"]);
        Assert.Equal("show running-config ", line.Complete("show run"));
        Assert.Null(line.Complete("show i"));   // ip / interfaces / inventory ... 候補が複数
    }

    [Fact]
    public void IosModesAndPrompts()
    {
        var (lab, run) = On("HQ-ACC-01");
        var c = lab.Console(lab["HQ-ACC-01"]);
        Assert.Equal("HQ-ACC-01#", c.Prompt);
        run("configure terminal");
        Assert.Equal("HQ-ACC-01(config)#", c.Prompt);
        run("interface GigabitEthernet1/0/5");
        Assert.Equal("HQ-ACC-01(config-if)#", c.Prompt);
        run("vlan 50");     // 上位モードのコマンド → そのモードへ移る
        Assert.Equal("HQ-ACC-01(config-vlan)#", c.Prompt);
        run("end");
        Assert.Equal("HQ-ACC-01#", c.Prompt);
        run("disable");
        Assert.Equal("HQ-ACC-01>", c.Prompt);
        Assert.Contains("% Invalid input detected", run("configure terminal"));
    }

    [Fact]
    public void IosEnableRequiresSecret()
    {
        var (lab, run) = On("HQ-ACC-01");
        var c = lab.Console(lab["HQ-ACC-01"]);
        run("disable");
        run("enable");
        Assert.True(c.MaskInput);
        run("wrong");
        run("enable");
        run("Cisco123!");
        Assert.Equal("HQ-ACC-01#", c.Prompt);
    }

    [Fact]
    public void IosUnsavedChangesAreLostOnReload()
    {
        var (lab, run) = On("HQ-ACC-01");
        run("configure terminal"); run("interface GigabitEthernet1/0/9"); run("description TEMP"); run("end");
        Assert.True(lab["HQ-ACC-01"].ConfigDirty);
        lab.Net.Reload(lab["HQ-ACC-01"], "Reload Command");
        Assert.Equal("UNUSED", lab["HQ-ACC-01"].Find("GigabitEthernet1/0/9").Cfg.Description);   // 保存済みの設定に戻る
    }

    [Fact]
    public void IosSavedChangesSurviveReload()
    {
        var (lab, run) = On("HQ-ACC-01");
        run("configure terminal"); run("interface GigabitEthernet1/0/9"); run("description KEEP"); run("end");
        run("write memory");
        Assert.False(lab["HQ-ACC-01"].ConfigDirty);
        lab.Net.Reload(lab["HQ-ACC-01"], "Reload Command");
        Assert.Equal("KEEP", lab["HQ-ACC-01"].Find("GigabitEthernet1/0/9").Cfg.Description);
    }

    [Fact]
    public void IosPipeIncludeAndSection()
    {
        var (_, run) = On("HQ-CORE-01");
        var inc = run("show running-config | include ^hostname");
        Assert.Equal("hostname HQ-CORE-01\n", inc);
        var sec = run("show running-config | section router ospf");
        Assert.StartsWith("router ospf 1", sec);
        Assert.Contains(" router-id 10.255.0.1", sec);
    }

    [Fact]
    public void IosTrunkAllowedWithoutAddReplacesList()
    {
        var (lab, run) = On("HQ-ACC-01");
        run("configure terminal"); run("interface TenGigabitEthernet1/1/1"); run("switchport trunk allowed vlan 40"); run("end");
        var a = lab["HQ-ACC-01"].Find("TenGigabitEthernet1/1/1").Cfg.Allowed;
        Assert.True(a.Contains(40));
        Assert.False(a.Contains(10));
    }

    [Fact]
    public void IosDoRunsExecFromConfig()
    {
        var (_, run) = On("HQ-DIST-01");
        run("configure terminal");
        Assert.Contains("Vlan10", run("do show ip interface brief"));
    }

    [Fact]
    public void IosPingSuccessAndFailure()
    {
        var (_, run) = On("HQ-DIST-01");
        var ok = run("ping 10.255.0.1");
        Assert.Contains("Success rate is 100 percent (5/5)", ok);
        var ng = run("ping 10.99.99.99");
        Assert.Contains("Success rate is 0 percent", ng);
    }

    [Fact]
    public void IosSshNeedsSourceInterfaceForAcl()
    {
        var (lab, run) = On("HQ-CORE-01");
        Assert.Contains("refused", run("ssh -l netadmin 10.255.0.3"));
        run("configure terminal"); run("ip ssh source-interface Loopback0"); run("end");
        run("ssh -l netadmin 10.255.0.3");
        run("Cisco123!");
        Assert.Equal("HQ-DIST-01", lab.Console(lab["HQ-CORE-01"]).Active.Dev.Name);
        run("exit");
        Assert.Equal("HQ-CORE-01", lab.Console(lab["HQ-CORE-01"]).Active.Dev.Name);
    }

    // ======================= NX-OS =======================
    [Fact]
    public void NxErrorFormatAndFeatureGating()
    {
        var (_, run) = On("DC-NX-01");
        Assert.Contains("% Invalid command at '^' marker.", run("show foo"));
        run("configure terminal");
        Assert.Contains("% Invalid command at '^' marker.", run("router bgp 65000"));
        run("feature bgp");
        Assert.DoesNotContain("Invalid", run("router bgp 65000"));
    }

    [Fact]
    public void NxShowWorksInConfigMode()
    {
        var (_, run) = On("DC-NX-01");
        run("configure terminal");
        Assert.Contains("vPC domain id", run("show vpc"));
    }

    [Fact]
    public void NxRunningConfigStyle()
    {
        var (_, run) = On("DC-NX-01");
        var o = run("show running-config");
        Assert.Contains("!Command: show running-config", o);
        Assert.Contains("version 10.4(5) Bios:version", o);
        Assert.Contains("feature vpc", o);
        Assert.Contains("\ninterface Vlan100\n  description DC-SERVER\n  no shutdown\n", o);
        Assert.Contains("  ip address 10.2.100.2/24", o);
        Assert.Contains("  ip router ospf 1 area 0.0.0.10", o);
    }

    [Fact]
    public void NxPingIsLinuxStyle()
    {
        var (_, run) = On("DC-NX-01");
        var o = run("ping 10.2.100.10");
        Assert.StartsWith("PING 10.2.100.10 (10.2.100.10): 56 data bytes", o);
        Assert.Contains("--- 10.2.100.10 ping statistics ---", o);
        Assert.Contains("0.00% packet loss", o);
    }

    [Fact]
    public void NxCopyRunStart()
    {
        var (lab, run) = On("DC-NX-01");
        var o = run("copy running-config startup-config");
        Assert.Contains("[########################################] 100%", o);
        Assert.Contains("Copy complete.", o);
        Assert.False(lab["DC-NX-01"].ConfigDirty);
    }

    [Fact]
    public void NxOperatorRoleIsReadOnly()
    {
        var (lab, run) = On("DC-NX-01");
        run("configure terminal");
        run("username viewer password Viewer#2026 role network-operator");
        run("end");
        var t = new IosSession(lab["DC-NX-01"], console: false);
        t.NxStartVty("viewer", "10.2.100.20", 1);
        Assert.Contains("Permission denied", t.Submit("configure terminal"));
    }

    // ======================= ASA =======================
    [Fact]
    public void AsaErrorFormatAndPrompt()
    {
        var (lab, run) = On("HQ-FW-01");
        Assert.Equal("HQ-FW-01# ", lab.Console(lab["HQ-FW-01"]).Prompt);
        var o = run("show nosuch");
        Assert.Contains("ERROR: % Invalid input detected at '^' marker.", o);
        run("configure terminal");
        Assert.Equal("HQ-FW-01(config)# ", lab.Console(lab["HQ-FW-01"]).Prompt);
    }

    [Fact]
    public void AsaRunningConfigHidesPasswords()
    {
        var (_, run) = On("HQ-FW-01");
        var o = run("show running-config");
        Assert.Contains("enable password ***** pbkdf2", o);
        Assert.Contains("username netadmin password ***** pbkdf2 privilege 15", o);
        Assert.Contains("ASA Version 9.22(1)2", o);
        Assert.Contains("Cryptochecksum:", o);
    }

    [Fact]
    public void AsaNameifAssignsDefaultSecurityLevel()
    {
        var (lab, run) = On("HQ-FW-01");
        run("configure terminal"); run("interface Ethernet1/12");
        Assert.Contains("INFO: Security level for \"inside2\" set to 0 by default.", run("nameif inside2"));
        Assert.Equal(0, lab["HQ-FW-01"].Find("Ethernet1/12").Cfg.SecurityLevel);
    }

    [Fact]
    public void AsaAclLineInsertAndHitCount()
    {
        var (lab, run) = On("HQ-FW-01");
        run("configure terminal");
        run("access-list OUTSIDE-IN line 1 extended permit icmp any object OBJ-DMZ-WEB echo");
        var acl = lab["HQ-FW-01"].Cfg.Acls["OUTSIDE-IN"];
        Assert.Equal("permit", acl.Entries[0].Action);
        Assert.Equal("icmp", acl.Entries[0].Proto);
        lab.Run("INET-SRV", "ping 203.0.113.10");
        Assert.True(acl.Entries[0].Hits > 0);
    }

    [Fact]
    public void AsaPacketTracerAllowAndDrop()
    {
        var (_, run) = On("HQ-FW-01");
        var ok = run("packet-tracer input outside tcp 192.0.2.100 40000 203.0.113.10 443");
        Assert.Contains("Type: UN-NAT", ok);
        Assert.Contains("Action: allow", ok);
        var ng = run("packet-tracer input outside tcp 192.0.2.100 40000 203.0.113.10 22");
        Assert.Contains("Action: drop", ng);
        Assert.Contains("(acl-drop) Flow is denied by configured rule", ng);
    }

    [Fact]
    public void AsaInsideToOutsidePatAndXlate()
    {
        var (lab, run) = On("HQ-FW-01");
        lab.Run("PC-SALES-01", "ping 192.0.2.100");
        var x = run("show xlate");
        Assert.Contains("ICMP PAT from inside:10.1.10.101/", x);
        Assert.Contains("to outside:203.0.113.2/", x);
    }

    // ======================= Windows =======================
    [Fact]
    public void WindowsIpconfigAndPowerShell()
    {
        var (lab, run) = On("PC-SALES-01");
        Assert.Contains("IPv4 アドレス . . . . . . . . . . . .: 10.1.10.", run("ipconfig"));
        Assert.Contains("認識されていません", run("Get-NetIPAddress"));
        run("powershell");
        Assert.StartsWith("PS C:\\Users\\user01>", lab.Console(lab["PC-SALES-01"]).Prompt);
        Assert.Contains("IPAddress         : 10.1.10.", run("Get-NetIPAddress"));
        run("exit");
        Assert.Equal("C:\\Users\\user01>", lab.Console(lab["PC-SALES-01"]).Prompt);
    }

    [Fact]
    public void WindowsTestNetConnectionThroughPat()
    {
        var (lab, run) = On("PC-SALES-01");
        run("powershell");
        // 宛先はインターネット上のサーバー。ASA の PAT を通って TCP 80 に接続できる
        var o = run("Test-NetConnection 192.0.2.100 -Port 80");
        Assert.Contains("TcpTestSucceeded : True", o);
        Assert.Contains("TcpTestSucceeded : False", run("Test-NetConnection 192.0.2.100 -Port 23"));
        var fw = lab.Run("HQ-FW-01", "show conn");
        Assert.Contains("192.0.2.100:80", fw);
    }

    [Fact]
    public void WindowsTracertThroughAsaHidesFirewall()
    {
        var (_, run) = On("PC-SALES-01");
        var o = run("tracert -d 192.0.2.100");
        Assert.Contains("10.1.10.2", o);
        Assert.DoesNotContain("10.0.0.54", o);     // ASA は TTL を減らさない
        Assert.Contains("192.0.2.100", o.Split('\n').Last(l => l.Contains("ms")));
    }
}
