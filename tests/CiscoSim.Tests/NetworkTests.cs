using CiscoSim.Engine;

namespace CiscoSim.Tests;

/// <summary>初期構成のネットワークの動作と、障害を入れたときの振る舞い。</summary>
public class NetworkTests
{
    static bool Reach(LabContext lab, string from, string dst) => lab.Net.Probe(lab[from], new PingOpts { Dst = Ip.Parse(dst) });
    static Iface I(LabContext lab, string d, string i) => lab[d].Find(i);

    [Theory]
    [InlineData("PC-SALES-01", "10.1.10.")]
    [InlineData("PC-ENG-01", "10.1.20.")]
    [InlineData("PC-SALES-02", "10.1.10.")]
    [InlineData("PC-ENG-02", "10.1.20.")]
    [InlineData("PC-BR1-01", "10.11.10.")]
    [InlineData("PC-BR2-01", "10.12.10.")]
    public void EveryPcGetsDhcpLease(string pc, string prefix)
    {
        var lab = new LabContext();
        Assert.StartsWith(prefix, Network.HostAddr(lab[pc]).Ip?.ToString());
    }

    [Theory]
    [InlineData("PC-SALES-01")]
    [InlineData("PC-ENG-02")]
    [InlineData("PC-BR1-01")]
    [InlineData("PC-BR2-01")]
    public void PcsReachDcAndInternet(string pc)
    {
        var lab = new LabContext();
        Assert.True(Reach(lab, pc, "10.2.100.10"), $"{pc} → SRV-AD-01");
        Assert.True(Reach(lab, pc, "10.2.110.20"), $"{pc} → SRV-FILE-01");
        Assert.True(Reach(lab, pc, "192.0.2.100"), $"{pc} → INET-SRV");
    }

    [Fact]
    public void InternetReachesPublicWebOnlyViaStaticNat()
    {
        var lab = new LabContext();
        Assert.True(lab.Net.ProbeTcp(lab["INET-SRV"], Ip.Parse("192.0.2.100"), Ip.Parse("203.0.113.10"), 80));
        Assert.False(lab.Net.ProbeTcp(lab["INET-SRV"], Ip.Parse("192.0.2.100"), Ip.Parse("203.0.113.10"), 22));
        Assert.False(Reach(lab, "INET-SRV", "10.1.10.101"));   // 社内アドレスはインターネットから見えない
    }

    [Fact]
    public void StpRootsFollowHsrpActive()
    {
        var lab = new LabContext();
        Assert.True(lab["HQ-DIST-01"].Op.Stp[10].IsRoot);
        Assert.True(lab["HQ-DIST-02"].Op.Stp[20].IsRoot);
        var te2 = I(lab, "HQ-ACC-01", "TenGigabitEthernet1/1/2").Op.Stp[10];
        Assert.Equal("Altn", te2.Role);
        Assert.Equal("BLK", te2.State);
    }

    [Fact]
    public void StpFailsOverWhenUplinkCut()
    {
        var lab = new LabContext();
        lab.Fault("CUT HQ-ACC-01 TenGigabitEthernet1/1/1");
        Assert.Equal("Root", I(lab, "HQ-ACC-01", "TenGigabitEthernet1/1/2").Op.Stp[10].Role);
        Assert.True(Reach(lab, "PC-SALES-01", "10.2.100.10"));
    }

    [Fact]
    public void EtherChannelBundlesBothMembers()
    {
        var lab = new LabContext();
        foreach (var d in new[] { "HQ-DIST-01", "HQ-DIST-02" })
        {
            Assert.True(I(lab, d, "HundredGigE1/0/49").Op.Bundled);
            Assert.True(I(lab, d, "HundredGigE1/0/50").Op.Bundled);
        }
        Assert.Contains("Po1(SU)", lab.Run("HQ-DIST-01", "show etherchannel summary"));
    }

    [Fact]
    public void HsrpFailoverAndPreempt()
    {
        var lab = new LabContext();
        bool Active(string d, string vlan) => lab[d].Op.Hsrp.Any(h => h.Iface.Num == vlan && h.State == "Active");
        Assert.True(Active("HQ-DIST-01", "10"));
        Assert.True(Active("HQ-DIST-02", "20"));
        lab.Fault("POWER HQ-DIST-01 off");
        Assert.True(Active("HQ-DIST-02", "10"));
        Assert.True(Reach(lab, "PC-SALES-01", "10.2.100.10"));
        lab.Fault("POWER HQ-DIST-01 on");
        Assert.True(Active("HQ-DIST-01", "10"));
    }

    [Fact]
    public void HsrpTrackLowersPriorityWhenUplinksFail()
    {
        var lab = new LabContext();
        lab.Fault("CUT HQ-DIST-01 HundredGigE1/0/51");
        lab.Fault("CUT HQ-DIST-01 HundredGigE1/0/52");
        Assert.Contains(lab["HQ-DIST-02"].Op.Hsrp, h => h.Iface.Num == "10" && h.State == "Active");
    }

    [Fact]
    public void HsrpAuthMismatchMakesBothActive()
    {
        var lab = new LabContext();
        lab.RunScript("HQ-DIST-02: configure terminal\nHQ-DIST-02: interface Vlan20\nHQ-DIST-02: standby 20 authentication md5 key-string Wrong\nHQ-DIST-02: end");
        Assert.Contains(lab["HQ-DIST-01"].Op.Hsrp, h => h.Iface.Num == "20" && h.State == "Active");
        Assert.Contains(lab["HQ-DIST-02"].Op.Hsrp, h => h.Iface.Num == "20" && h.State == "Active");
        Assert.Contains("%HSRP-4-BADAUTH", lab.Run("HQ-DIST-01", "show logging | include HSRP"));
    }

    [Theory]
    [InlineData("HQ-CORE-01", 6)]   // CORE-02(Po1)、DIST×2、WAN×2、DC-NX×2 のうち p2p 隣接 … 実際の数
    [InlineData("HQ-DIST-01", 2)]
    [InlineData("DC-NX-01", 2)]
    [InlineData("HQ-WAN-01", 2)]
    public void OspfAdjacenciesAreFull(string dev, int minFull)
    {
        var lab = new LabContext();
        var full = lab[dev].Op.OspfNbrs.Count(n => n.State == "FULL");
        Assert.True(full >= minFull, $"{dev}: FULL {full}");
        Assert.DoesNotContain(lab[dev].Op.OspfNbrs, n => n.State != "FULL");
    }

    [Fact]
    public void OspfSummaryAndDefaultRoute()
    {
        var lab = new LabContext();
        var rib = lab["HQ-DIST-01"].Op.RibOf("");
        Assert.Contains(rib, r => r.P.ToString() == "10.2.0.0/16" && r.Code == "O IA");
        Assert.DoesNotContain(rib, r => r.P.ToString() == "10.2.100.0/24");
        Assert.Contains(rib, r => r.P.Len == 0 && r.Code == "O*E2");
        Assert.Contains(lab["HQ-CORE-01"].Op.RibOf(""), r => r.P.ToString() == "10.2.0.0/16" && r.Summary);
    }

    [Fact]
    public void OspfMtuMismatchStopsInExchange()
    {
        var lab = new LabContext();
        lab.RunScript("DC-NX-01: configure terminal\nDC-NX-01: interface Ethernet1/47\nDC-NX-01: mtu 9216\nDC-NX-01: end");
        var n = lab["DC-NX-01"].Op.OspfNbrs.First(x => x.Local.If.Name == "Ethernet1/47");
        Assert.True(n.State is "EXSTART" or "EXCHANGE", n.State);
    }

    [Fact]
    public void OspfHelloMismatchDropsAdjacency()
    {
        var lab = new LabContext();
        lab.RunScript("HQ-DIST-02: configure terminal\nHQ-DIST-02: interface HundredGigE1/0/51\nHQ-DIST-02: ip ospf hello-interval 5\nHQ-DIST-02: end");
        Assert.DoesNotContain(lab["HQ-DIST-02"].Op.OspfNbrs, n => n.Rid.ToString() == "10.255.0.1" && n.State == "FULL");
    }

    [Fact]
    public void BgpSessionsAndBestPath()
    {
        var lab = new LabContext();
        foreach (var d in new[] { "HQ-WAN-01", "HQ-WAN-02", "BR1-RTR", "BR2-RTR", "HQ-INET-01" })
            Assert.True(lab[d].Op.Bgp.Sessions.All(s => s.Established), d);
        var pe = lab["CARRIER-PE01"].Op.Bgp.Table.First(kv => kv.Key.ToString() == "10.1.0.0/16").Value;
        var best = pe.Single(p => p.Best);
        Assert.Single(best.AsPath);                  // HQ-WAN-01 経由(prepend なし)
        Assert.Contains(lab["BR1-RTR"].Op.RibOf(""), r => r.P.ToString() == "10.1.0.0/16" && r.Code == "B");
    }

    [Fact]
    public void WanFailoverToSecondary()
    {
        var lab = new LabContext();
        lab.Fault("CUT HQ-WAN-01 GigabitEthernet0/0/0");
        var pe = lab["CARRIER-PE01"].Op.Bgp.Table.First(kv => kv.Key.ToString() == "10.1.0.0/16").Value;
        Assert.Equal(3, pe.Single(p => p.Best).AsPath.Count);
        Assert.True(Reach(lab, "PC-BR1-01", "10.1.10.101"));
    }

    [Fact]
    public void BgpWrongRemoteAsKeepsSessionDown()
    {
        var lab = new LabContext();
        lab.RunScript("BR2-RTR: configure terminal\nBR2-RTR: router bgp 65012\nBR2-RTR: neighbor 172.16.12.2 remote-as 64601\nBR2-RTR: end");
        Assert.DoesNotContain(lab["BR2-RTR"].Op.Bgp.Sessions, s => s.Established);
        Assert.False(Reach(lab, "PC-BR2-01", "10.2.100.10"));
    }

    [Fact]
    public void BranchLocalBreakoutWithSlaFailover()
    {
        var lab = new LabContext();
        Assert.Contains(lab["BR1-RTR"].Op.RibOf(""), r => r.P.Len == 0 && r.Code.StartsWith("S"));
        lab.Run("PC-BR1-01", "ping 192.0.2.100");
        Assert.Contains("198.51.100.6", lab.Run("BR1-RTR", "show ip nat translations"));
        lab.Fault("CUT BR1-RTR GigabitEthernet0/0/2");
        Assert.False(lab["BR1-RTR"].Op.Tracks[10]);
        Assert.Contains(lab["BR1-RTR"].Op.RibOf(""), r => r.P.Len == 0 && r.Code.StartsWith("B"));
        Assert.True(Reach(lab, "PC-BR1-01", "192.0.2.100"));   // 本社経由で出る
    }

    [Fact]
    public void VpcRolesAndPeerLinkFailure()
    {
        var lab = new LabContext();
        Assert.Equal("primary", lab["DC-NX-01"].Op.VpcRole);
        Assert.Equal("secondary", lab["DC-NX-02"].Op.VpcRole);
        Assert.True(lab["DC-NX-01"].Op.VpcPeerOk);
        lab.Fault("CUT DC-NX-01 Ethernet1/53");
        lab.Fault("CUT DC-NX-01 Ethernet1/54");
        Assert.True(lab["DC-NX-02"].Op.VpcSuspendSvis);
        Assert.Equal("down*", lab["DC-NX-02"].Op.Vpcs[10].Status);
        Assert.Equal("up", lab["DC-NX-01"].Op.Vpcs[10].Status);
        Assert.True(Reach(lab, "PC-SALES-01", "10.2.100.10"));
    }

    [Fact]
    public void VpcDualActiveWhenKeepaliveAlsoDown()
    {
        var lab = new LabContext();
        lab.Fault("CUT DC-NX-01 mgmt0");
        lab.Fault("CUT DC-NX-01 Ethernet1/53");
        lab.Fault("CUT DC-NX-01 Ethernet1/54");
        Assert.False(lab["DC-NX-02"].Op.VpcSuspendSvis);
        Assert.Contains("DUAL_ACTIVE", lab.Run("DC-NX-02", "show logging last 20"));
    }

    [Fact]
    public void VpcTypeOneMismatchSuspendsSecondaryOnly()
    {
        var lab = new LabContext();
        lab.RunScript("DC-NX-02: configure terminal\nDC-NX-02: interface port-channel10\nDC-NX-02: switchport access vlan 110\nDC-NX-02: end");
        // access VLAN は Type-1 ではないが Allowed VLANs として表示される。ポート・モードの違いは Type-1
        lab.RunScript("DC-NX-02: configure terminal\nDC-NX-02: interface port-channel11\nDC-NX-02: switchport mode trunk\nDC-NX-02: end");
        Assert.Equal("down*", lab["DC-NX-02"].Op.Vpcs[11].Status);
        Assert.Equal("up", lab["DC-NX-01"].Op.Vpcs[11].Status);
    }

    [Fact]
    public void RogueSwitchTriggersBpduGuardAndRecovers()
    {
        var lab = new LabContext();
        lab.Fault("ROGUE HQ-ACC-01 GigabitEthernet1/0/1");
        Assert.Equal("bpduguard", I(lab, "HQ-ACC-01", "GigabitEthernet1/0/1").ErrDisabled);
        lab.Fault("UNROGUE");
        Assert.Equal("PC-SALES-01", I(lab, "HQ-ACC-01", "GigabitEthernet1/0/1").PeerIface.Dev.Name);
        lab.RunScript("HQ-ACC-01: configure terminal\nHQ-ACC-01: interface GigabitEthernet1/0/1\nHQ-ACC-01: shutdown\nHQ-ACC-01: no shutdown\nHQ-ACC-01: end");
        Assert.Null(I(lab, "HQ-ACC-01", "GigabitEthernet1/0/1").ErrDisabled);
        Assert.True(Reach(lab, "PC-SALES-01", "10.2.100.10"));
    }

    [Fact]
    public void NativeVlanMismatchIsLoggedByCdp()
    {
        var lab = new LabContext();
        lab.RunScript("HQ-ACC-01: configure terminal\nHQ-ACC-01: interface TenGigabitEthernet1/1/1\nHQ-ACC-01: switchport trunk native vlan 1\nHQ-ACC-01: end");
        Assert.Contains("%CDP-4-NATIVE_VLAN_MISMATCH", lab.Run("HQ-ACC-01", "show logging | include NATIVE"));
    }

    [Fact]
    public void DhcpSnoopingWithoutTrustBreaksDhcp()
    {
        var lab = new LabContext();
        lab.RunScript("HQ-ACC-02: configure terminal\nHQ-ACC-02: interface range TenGigabitEthernet1/1/1 - 2\nHQ-ACC-02: no ip dhcp snooping trust\nHQ-ACC-02: end\nPC-ENG-02: ipconfig /release\nPC-ENG-02: ipconfig /renew");
        Assert.StartsWith("169.254.", Network.HostAddr(lab["PC-ENG-02"]).Ip?.ToString());
    }

    [Fact]
    public void StaticBlackholeOnWanBreaksBranchToDc()
    {
        var lab = new LabContext();
        lab.RunScript("HQ-WAN-01: configure terminal\nHQ-WAN-01: ip route 10.2.0.0 255.255.0.0 Null0 name BGP-AGGREGATE\nHQ-WAN-01: end");
        Assert.False(Reach(lab, "PC-BR1-01", "10.2.100.10"));
    }

    [Fact]
    public void CableCutProducesLinkLogsOnBothEnds()
    {
        var lab = new LabContext();
        lab.Fault("CUT HQ-CORE-01 TwentyFiveGigE1/0/3");
        Assert.Contains("%LINK-3-UPDOWN: Interface TwentyFiveGigE1/0/3, changed state to down", lab.Run("HQ-CORE-01", "show logging | include UPDOWN"));
        Assert.Contains("%ETHPORT-5-IF_DOWN_LINK_FAILURE: Interface Ethernet1/47 is down (Link failure)", lab.Run("DC-NX-01", "show logging | include Ethernet1/47"));
    }

    [Fact]
    public void PowerOffAndOnRestoresStartupConfig()
    {
        var lab = new LabContext();
        lab.RunScript("HQ-CORE-02: configure terminal\nHQ-CORE-02: hostname CHANGED\nHQ-CORE-02: end");
        Assert.Equal("CHANGED", lab["HQ-CORE-02"].Hostname);
        lab.Fault("POWER HQ-CORE-02 off");
        lab.Fault("POWER HQ-CORE-02 on");
        Assert.Equal("HQ-CORE-02", lab["HQ-CORE-02"].Hostname);
        Assert.True(lab["HQ-CORE-02"].Op.OspfNbrs.Count(n => n.State == "FULL") >= 4);
    }
}
