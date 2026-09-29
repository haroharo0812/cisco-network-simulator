using System.Globalization;
using System.Text;

namespace CiscoSim.Engine;

public static partial class IosShow
{
    // ======================= ACL・prefix-list・route-map =======================
    public static void AccessLists(CmdCtx c)
    {
        var d = c.Dev;
        var name = c.A.Str("acl");
        var sb = new StringBuilder();
        foreach (var a in d.Cfg.Acls.Values.Where(a => name == null || a.Name == name))
        {
            sb.Append($"{(a.Extended ? "Extended" : "Standard")} IP access list {a.Name}\n");
            foreach (var e in a.Entries)
            {
                var t = AclSyntax.ShowText(e, !a.Extended);
                if (t == null) continue;
                sb.Append($"    {e.Seq} {t}\n");
            }
        }
        c.W(sb.ToString());
    }

    public static void PrefixList(CmdCtx c)
    {
        var d = c.Dev;
        var name = c.A.Str("name");
        bool detail = c.A.Has("detail");
        var sb = new StringBuilder();
        foreach (var pl in d.Cfg.PrefixLists.Values.Where(p => name == null || p.Name == name))
        {
            sb.Append($"ip prefix-list {pl.Name}: {pl.Entries.Count} entries\n");
            if (detail)
            {
                if (pl.Description != null) sb.Append($"   Description: {pl.Description}\n");
                sb.Append($"   count: {pl.Entries.Count}, range entries: {pl.Entries.Count(e => e.Ge != null || e.Le != null)}, sequences: {pl.Entries.FirstOrDefault()?.Seq} - {pl.Entries.LastOrDefault()?.Seq}, refcount: 3\n");
            }
            foreach (var e in pl.Entries)
                sb.Append($"   seq {e.Seq} {(e.Permit ? "permit" : "deny")} {e.P}{(e.Ge != null ? " ge " + e.Ge : "")}{(e.Le != null ? " le " + e.Le : "")}{(detail ? " (hit count: 0, refcount: 1)" : "")}\n");
        }
        c.W(sb.ToString());
    }

    public static void RouteMap(CmdCtx c)
    {
        var d = c.Dev;
        var name = c.A.Str("name");
        var sb = new StringBuilder();
        foreach (var rm in d.Cfg.RouteMaps.Values.Where(r => name == null || r.Name == name))
            foreach (var e in rm.Entries.Values)
            {
                sb.Append($"route-map {rm.Name}, {(e.Permit ? "permit" : "deny")}, sequence {e.Seq}\n  Match clauses:\n");
                foreach (var x in e.MatchPrefixLists) sb.Append($"    ip address prefix-lists: {x} \n");
                foreach (var x in e.MatchAcls) sb.Append($"    ip address (access-lists): {x} \n");
                foreach (var x in e.MatchInterfaces) sb.Append($"    interface {x} \n");
                if (e.MatchTag != null) sb.Append($"    tag {e.MatchTag} \n");
                sb.Append("  Set clauses:\n");
                if (e.SetLocalPref != null) sb.Append($"    local-preference {e.SetLocalPref}\n");
                if (e.SetPrepend.Count > 0) sb.Append($"    as-path prepend {string.Join(" ", e.SetPrepend)}\n");
                if (e.SetMetric != null) sb.Append($"    metric {e.SetMetric}\n");
                if (e.SetMetricType != null) sb.Append($"    metric-type {e.SetMetricType}\n");
                if (e.SetWeight != null) sb.Append($"    weight {e.SetWeight}\n");
                if (e.SetCommunity != null) sb.Append($"    community {e.SetCommunity}\n");
                if (e.SetNextHop != null) sb.Append($"    ip next-hop {e.SetNextHop}\n");
                if (e.SetTag != null) sb.Append($"    tag {e.SetTag}\n");
                sb.Append("  Policy routing matches: 0 packets, 0 bytes\n");
            }
        c.W(sb.ToString());
    }

    // ======================= NAT =======================
    public static void NatTranslations(CmdCtx c)
    {
        var d = c.Dev;
        var proto = c.A.Keywords.FirstOrDefault(k => k is "icmp" or "tcp" or "udp");
        bool verbose = c.A.Has("verbose");
        var sb = new StringBuilder("Pro  Inside global         Inside local          Outside local         Outside global\n");
        var list = d.St.Nat.Where(e => proto == null || e.Proto == proto).OrderBy(e => e.Static ? 0 : 1).ThenBy(e => e.InLocal).ToList();
        foreach (var e in list)
        {
            string ig = e.Proto == null ? e.InGlobal.ToString() : $"{e.InGlobal}:{e.InGlobalPort}";
            string il = e.Proto == null ? e.InLocal.ToString() : $"{e.InLocal}:{e.InLocalPort}";
            string ol = e.Proto == null ? "---" : $"{e.OutLocal}:{(e.Proto == "icmp" ? e.InLocalPort : e.OutPort)}";
            string og = e.Proto == null ? "---" : $"{e.OutGlobal}:{(e.Proto == "icmp" ? e.InGlobalPort : e.OutPort)}";
            sb.Append($"{Pad(e.Proto ?? "---", 5)}{Pad(ig, 22)}{Pad(il, 22)}{Pad(ol, 22)}{og}\n");
            if (verbose) sb.Append($"        create {Age(c.Net.Now - e.Created)}, use {Age(c.Net.Now - e.Used)}, timeout:{(e.Static ? "0" : e.Proto == "icmp" ? "60000" : "86400000")}, left {(e.Static ? "never" : "00:00:59")}, Map-Id(In): 1, \n        flags: \n{(e.Static ? "static" : "extended")}, use_count: {(e.Static ? list.Count(x => !x.Static && x.InLocal == e.InLocal) : 0)}, entry-id: {H(il) % 300}, lc_entries: 0\n");
        }
        sb.Append($"Total number of translations: {list.Count}\n");
        c.W(sb.ToString());
    }

    public static void NatStatistics(CmdCtx c)
    {
        var d = c.Dev;
        var st = d.St;
        int stat = st.Nat.Count(e => e.Static), dyn = st.Nat.Count(e => !e.Static);
        var sb = new StringBuilder();
        sb.Append($"Total active translations: {st.Nat.Count} ({stat} static, {dyn} dynamic; {st.Nat.Count(e => e.Proto != null)} extended)\n");
        sb.Append($"Outside interfaces:\n  {string.Join(", ", d.Live.Where(i => i.Cfg.NatOutside).Select(i => i.Name))}\n");
        sb.Append($"Inside interfaces: \n  {string.Join(", ", d.Live.Where(i => i.Cfg.NatInside).Select(i => i.Name))}\n");
        sb.Append($"Hits: {st.NatHits}  Misses: {st.NatMisses}\nExpired translations: 0\nDynamic mappings:\n");
        int id = 1;
        foreach (var r in d.Cfg.NatRules.Where(r => !r.Static))
        {
            sb.Append("-- Inside Source\n");
            if (r.Iface != null) sb.Append($"[Id: {id}] access-list {r.Acl} interface {r.Iface} refcount {st.Nat.Count(e => !e.Static)}\n");
            else if (r.Pool != null && d.Cfg.NatPools.TryGetValue(r.Pool, out var pool))
            {
                int total = (int)(pool.End.V - pool.Start.V + 1), alloc = st.Nat.Where(e => !e.Static).Select(e => e.InGlobal).Distinct().Count();
                sb.Append($"[Id: {id}] access-list {r.Acl} pool {r.Pool} refcount {st.Nat.Count(e => !e.Static)}\n pool {r.Pool}: id {id}, netmask {pool.Mask}\n        start {pool.Start} end {pool.End}\n        type generic, total addresses {total}, allocated {alloc} ({alloc * 100 / Math.Max(1, total)}%), misses 0\n");
            }
            id++;
        }
        sb.Append("nat-limit statistics:\n max entry: max allowed 0, used 0, missed 0\nIn-to-out drops: 0  Out-to-in drops: 0\nPool stats drop: 0  Mapping stats drop: 0\nPort block alloc fail: 0\nIP alias add fail: 0\nLimit entry add fail: 0\n");
        c.W(sb.ToString());
    }

    // ======================= DHCP サーバー =======================
    public static void DhcpBinding(CmdCtx c)
    {
        var d = c.Dev;
        var only = c.A.IpOpt("ip");
        var sb = new StringBuilder("Bindings from all pools not associated with VRF:\nIP address      Client-ID/              Lease expiration        Type       State      Interface\n                Hardware address/\n                User name\n");
        foreach (var b in d.St.DhcpBindings.Values.Where(b => only == null || b.Ip == only).OrderBy(b => b.Ip))
        {
            var exp = b.Infinite ? "Infinite" : b.Expires.ToUniversalTime().AddHours(d.Cfg.TzHours).ToString("MMM dd yyyy hh:mm tt", CultureInfo.InvariantCulture);
            sb.Append($"{Pad(b.Ip.ToString(), 16)}{Pad(b.ClientId, 24)}{Pad(exp, 24)}{Pad(b.Type, 11)}{Pad("Active", 11)}{b.Iface}\n");
        }
        c.W(sb.ToString());
    }

    public static void DhcpPool(CmdCtx c)
    {
        var d = c.Dev;
        var name = c.A.Str("name");
        var sb = new StringBuilder();
        foreach (var p in d.Cfg.DhcpPools.Values.Where(p => name == null || p.Name == name))
        {
            sb.Append($"\nPool {p.Name} :\n");
            if (p.Network == null) { sb.Append(" Utilization mark (high/low)    : 100 / 0\n Subnet size (first/next)       : 0 / 0 \n Total addresses                : 0\n Leased addresses               : 0\n Excluded addresses             : 0\n Pending event                  : none\n 0 subnet is currently in the pool :\n"); continue; }
            var net = p.Network.Value;
            int total = (int)(net.BroadcastAddr.V - net.Net.V - 1);
            int excluded = 0;
            for (uint a = net.Net.V + 1; a < net.BroadcastAddr.V; a++) if (d.Cfg.DhcpExcluded.Any(x => new Ip(a) >= x.Lo && new Ip(a) <= x.Hi)) excluded++;
            int leased = d.St.DhcpBindings.Values.Count(b => b.Pool == p.Name);
            var cur = d.St.DhcpBindings.Values.Where(b => b.Pool == p.Name).Select(b => b.Ip).DefaultIfEmpty(net.Net).Max().Add(1);
            sb.Append($" Utilization mark (high/low)    : 100 / 0\n Subnet size (first/next)       : 0 / 0 \n Total addresses                : {total}\n Leased addresses               : {leased}\n Excluded addresses             : {excluded}\n Pending event                  : none\n 1 subnet is currently in the pool :\n Current index        IP address range                    Leased/Excluded/Total\n {Pad(cur.ToString(), 21)}{Pad(net.Net.Add(1).ToString(), 17)}- {Pad(net.BroadcastAddr.Add(-1).ToString(), 17)} {leased} / {excluded} / {total}\n");
        }
        c.W(sb.ToString());
    }

    public static void DhcpConflict(CmdCtx c) => c.W("IP address        Detection method   Detection time          VRF\n");

    public static void DhcpStats(CmdCtx c)
    {
        var d = c.Dev;
        int n = d.St.DhcpServerMsgs;
        c.W($"Memory usage         {23456 + d.St.DhcpBindings.Count * 212}\nAddress pools        {d.Cfg.DhcpPools.Count}\nDatabase agents      0\nAutomatic bindings   {d.St.DhcpBindings.Count}\nManual bindings      0\nExpired bindings     0\nMalformed messages   0\nSecure arp entries   0\nRenew messages       0\nWorkspace timeouts   0\nStatic routes        0\nRelay bindings       0\nRelay bindings active        0\nRelay bindings terminated    0\nRelay bindings selecting     0\n\nMessage              Received\nBOOTREQUEST          0\nDHCPDISCOVER         {n / 4}\nDHCPREQUEST          {n / 4}\nDHCPDECLINE          0\nDHCPRELEASE          0\nDHCPINFORM           0\n\nMessage              Sent\nBOOTREPLY            0\nDHCPOFFER            {n / 4}\nDHCPACK              {n / 4}\nDHCPNAK              0\n");
    }

    // ======================= SSH・AAA =======================
    public static void IpSsh(CmdCtx c)
    {
        var d = c.Dev;
        bool on = d.Cfg.RsaModulus != null;
        c.W(on
            ? $"SSH Enabled - version {(d.Cfg.SshV2 ? "2.0" : "1.99")}\nAuthentication methods:publickey,keyboard-interactive,password\nAuthentication Publickey Algorithms:rsa-sha2-512,rsa-sha2-256,ssh-rsa\nHostkey Algorithms:rsa-sha2-512,rsa-sha2-256,ssh-rsa\nEncryption Algorithms:aes128-gcm,aes256-gcm,aes128-ctr,aes192-ctr,aes256-ctr\nMAC Algorithms:hmac-sha2-256-etm@openssh.com,hmac-sha2-512-etm@openssh.com,hmac-sha2-256,hmac-sha2-512\nKEX Algorithms:ecdh-sha2-nistp256,ecdh-sha2-nistp384,ecdh-sha2-nistp521,diffie-hellman-group14-sha256,diffie-hellman-group16-sha512\nAuthentication timeout: {d.Cfg.SshTimeout ?? 120} secs; Authentication retries: {d.Cfg.SshRetries ?? 3}\nMinimum expected Diffie Hellman key size : 2048 bits\nIOS Keys in SECSH format(ssh-rsa, base64 encoded): {d.Fqdn}\nssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABAQC{Convert.ToBase64String(BitConverter.GetBytes(H(d.Name))).TrimEnd('=')}...\n"
            : "SSH Disabled - version 2.0\n%Please create RSA keys to enable SSH (and of atleast 768 bits for SSH v2).\nAuthentication methods:publickey,keyboard-interactive,password\nAuthentication timeout: 120 secs; Authentication retries: 3\nMinimum expected Diffie Hellman key size : 2048 bits\n");
    }

    public static void Ssh(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("Connection Version Mode Encryption  Hmac\t\t Compression    State           Username\n");
        int n = 0;
        foreach (var t in AllTerminals(c.Net).Where(t => t.Dev == d && !t.IsConsole && !t.Closed))
            sb.Append($"{n++,-10} 2.0     IN   aes256-ctr  hmac-sha2-256    none      Session started       {t.User}\n{n - 1,-10} 2.0     OUT  aes256-ctr  hmac-sha2-256    none      Session started       {t.User}\n");
        if (n == 0) sb.Append("%No SSHv2 server connections running.\n");
        c.W(sb.ToString());
    }

    /// <summary>ネットワーク上で開いている端末(SSH 先を含む)。画面側が登録する。</summary>
    public static Func<Network, IEnumerable<Terminal>> TerminalsProvider;
    static IEnumerable<Terminal> AllTerminals(Network n) => TerminalsProvider?.Invoke(n) ?? Enumerable.Empty<Terminal>();

    public static void RsaKey(CmdCtx c)
    {
        var d = c.Dev;
        if (d.Cfg.RsaModulus == null) { c.Wl("% Key pair was generated at: \n% No RSA keys configured"); return; }
        c.W($"% Key pair was generated at: {c.Net.DeviceTime(d).AddDays(-30):HH:mm:ss} {c.Net.TzLabel(d)} {c.Net.DeviceTime(d).AddDays(-30):MMM d yyyy}\nKey name: {d.Fqdn}\nKey type: RSA KEYS\n Storage Device: private-config\n Usage: General Purpose Key\n Key is not exportable. Redundancy enabled.\n Key Data:\n  30820122 300D0609 2A864886 F70D0101 01050003 82010F00 3082010A 02820101 \n  00{H(d.Name):X8} {H(d.Fqdn):X8} 8D7E2B4C 11A0F3D2 7C19E6B5 0A4F8D21 93C7E0B4 \n  ... (以下省略)\n");
    }

    public static void AaaServers(CmdCtx c)
    {
        var sb = new StringBuilder();
        foreach (var t in c.Dev.Cfg.TacacsServers.Values)
            sb.Append($"\nTACACS+: id 1, priority 1, host {t.Address}, auth-port 49, tacacs server {t.Name} \n     State: current DEAD, duration {Age(TimeSpan.FromMinutes(42))}, previous duration 0s\n     Dead: total time 42m, count 1\n     Authen: request 3, timeouts 3, failover 0, retransmission 0\n             Response: accept 0, reject 0, error 0\n     (シミュレーター注記: TACACS+ サーバー(Cisco ISE)は模擬していないため、方式リストの次の local で認証します)\n");
        c.W(sb.Length == 0 ? "No servers configured\n" : sb.ToString());
    }

    public static void Tacacs(CmdCtx c)
    {
        var sb = new StringBuilder();
        foreach (var t in c.Dev.Cfg.TacacsServers.Values)
            sb.Append($"\nTacacs+ Server - public  :\n               Server name: {t.Name}\n            Server address: {t.Address}\n               Server port: 49\n              Socket opens:          3\n             Socket closes:          3\n             Socket aborts:          0\n             Socket errors:          0\n           Socket Timeouts:          3\n   Failed Connect Attempts:          3\n        Total Packets Sent:          0\n        Total Packets Recv:          0\n");
        c.W(sb.ToString());
    }

    // ======================= ログ・時刻 =======================
    public static void Logging(CmdCtx c)
    {
        var d = c.Dev;
        var cfg = d.Cfg;
        var sb = new StringBuilder();
        int n = d.St.Log.Count;
        sb.Append($"Syslog logging: enabled (0 messages dropped, 0 messages rate-limited, 0 flushes, 0 overruns, xml disabled, filtering disabled)\n\nNo Active Message Discriminator.\n\n\n\nNo Inactive Message Discriminator.\n\n\n");
        sb.Append(cfg.LoggingConsoleOff ? "    Console logging: disabled\n" : $"    Console logging: level {cfg.LoggingConsoleLevel ?? "debugging"}, {n} messages logged, xml disabled,\n                     filtering disabled\n");
        sb.Append("    Monitor logging: level debugging, 0 messages logged, xml disabled,\n                     filtering disabled\n");
        sb.Append(cfg.LoggingBufferedLevel != null ? $"    Buffer logging:  level {cfg.LoggingBufferedLevel}, {n} messages logged, xml disabled,\n                    filtering disabled\n" : "    Buffer logging:  disabled, xml disabled,\n                     filtering disabled\n");
        sb.Append("    Exception Logging: size (4096 bytes)\n    Count and timestamp logging messages: disabled\n    File logging: disabled\n    Persistent logging: disabled\n\nNo active filter modules.\n\n");
        sb.Append($"    Trap logging: level {cfg.LoggingTrapLevel ?? "informational"}, {n} message lines logged\n");
        foreach (var h in cfg.LoggingHosts) sb.Append($"        Logging to {h}  (udp port 514, audit disabled,\n              link up),\n              {n} message lines logged, \n              0 message lines rate-limited, \n              0 message lines dropped-by-MD, \n              xml disabled, sequence number disabled\n              filtering disabled\n        Logging Source-Interface:       VRF Name:\n        {cfg.LoggingSourceIface ?? ""}\n");
        sb.Append("\nLog Buffer (" + (cfg.LoggingBufferedSize ?? 4096) + " bytes):\n\n");
        if (cfg.LoggingBufferedLevel != null)
        {
            int lvl = Network.SevLevel(cfg.LoggingBufferedLevel);
            foreach (var l in d.St.Log.Where(l => l.Sev <= lvl)) sb.Append(l.Text).Append('\n');
        }
        c.W(sb.ToString());
    }

    public static void Clock(CmdCtx c)
    {
        var d = c.Dev;
        var t = c.Net.DeviceTime(d);
        var star = c.Net.NtpSynced(d) ? "" : "*";
        c.Wl($"{star}{t:HH:mm:ss.fff} {c.Net.TzLabel(d)} {t.ToString("ddd MMM d yyyy", CultureInfo.InvariantCulture)}");
        if (c.A.Has("detail")) c.Wl(c.Net.NtpSynced(d) ? "Time source is NTP" : "No time source");
    }

    public static void NtpStatus(CmdCtx c)
    {
        var d = c.Dev;
        if (d.Cfg.NtpServers.Count == 0 && !d.Cfg.NtpMaster) { c.Wl("%NTP is not enabled."); return; }
        bool sync = c.Net.NtpSynced(d);
        var srv = d.Cfg.NtpServers.FirstOrDefault();
        var t = c.Net.DeviceTime(d);
        if (sync)
            c.W($"Clock is synchronized, stratum {(d.Cfg.NtpMaster ? d.Cfg.NtpMasterStratum ?? 8 : 3)}, reference is {(d.Cfg.NtpMaster ? "127.127.1.1" : srv.Ip.ToString())}\nnominal freq is 250.0000 Hz, actual freq is 250.0000 Hz, precision is 2**10\nntp uptime is {(long)(c.Net.Now - d.BootTime).TotalSeconds * 100} (1/100 of seconds), resolution is 4000\nreference time is {H(d.Name):X8}.{H(d.Name + "r"):X8} ({t.AddSeconds(-40):HH:mm:ss.fff} {c.Net.TzLabel(d)} {t:ddd MMM d yyyy})\nclock offset is 0.4972 msec, root delay is 1.07 msec\nroot dispersion is 3.34 msec, peer dispersion is 1.94 msec\nloopfilter state is 'CTRL' (Normal Controlled Loop), drift is 0.000000000 s/s\nsystem poll interval is 1024, last update was 40 sec ago.\n");
        else
            c.W($"Clock is unsynchronized, stratum 16, no reference clock\nnominal freq is 250.0000 Hz, actual freq is 250.0000 Hz, precision is 2**10\nntp uptime is {(long)(c.Net.Now - d.BootTime).TotalSeconds * 100} (1/100 of seconds), resolution is 4000\nreference time is 00000000.00000000 (00:00:00.000 UTC Mon Jan 1 1900)\nclock offset is 0.0000 msec, root delay is 0.00 msec\nroot dispersion is 0.00 msec, peer dispersion is 0.00 msec\nloopfilter state is 'NSET' (Never set), drift is 0.000000000 s/s\nsystem poll interval is 64, never updated.\n");
    }

    public static void NtpAssoc(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("\n  address         ref clock       st   when   poll reach  delay  offset   disp\n");
        foreach (var s in d.Cfg.NtpServers)
        {
            bool ok = c.Net.NtpSynced(d) && c.Net.Reachable(d, s.Ip);
            sb.Append(ok ? $"*~{Pad(s.Ip.ToString(), 16)}{Pad("127.127.1.1", 16)}{RPad(2, 2)} {RPad(40 + H(s.Ip.ToString()) % 900, 6)} {RPad(1024, 6)} {RPad(377, 5)} {RPad("1.072", 6)} {RPad("0.497", 7)} {RPad("1.941", 6)}\n"
                         : $" ~{Pad(s.Ip.ToString(), 16)}{Pad(".INIT.", 16)}{RPad(16, 2)} {RPad("-", 6)} {RPad(64, 6)} {RPad(0, 5)} {RPad("0.000", 6)} {RPad("0.000", 7)} {RPad("15937.", 6)}\n");
        }
        sb.Append(" * sys.peer, # selected, + candidate, - outlyer, x falseticker, ~ configured\n");
        c.W(sb.ToString());
    }

    // ======================= 端末・ユーザー =======================
    public static void Users(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("    Line       User       Host(s)              Idle       Location\n");
        foreach (var t in AllTerminals(c.Net).Where(t => t.Dev == d && !t.Closed && (t is IosSession s ? s.LoggedIn : true)))
        {
            var me = t == c.T ? "*" : " ";
            var line = t.IsConsole ? "0 con 0" : $"{(866 + t.VtyNo)} vty {t.VtyNo}";
            sb.Append($"{me}{Pad(line, 11)}{Pad(t.User ?? "", 11)}{Pad(t.Remote != null && !t.Remote.Closed ? t.Remote.Dev.Hostname : "idle", 21)}{Pad(Age(c.Net.Now - (t.LastInput == default ? c.Net.Now : t.LastInput)), 11)}{t.FromIp}\n");
        }
        sb.Append("\n  Interface    User               Mode         Idle     Peer Address\n\n");
        c.W(sb.ToString());
    }

    public static void Line(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("   Tty Line Typ     Tx/Rx    A Modem  Roty AccO AccI  Uses   Noise  Overruns   Int\n");
        sb.Append($"*    0    0 CTY              -    -      -    -    -     0       0     0/0       -\n");
        foreach (var l in d.Cfg.Lines.Where(l => l.Kind == "vty").OrderBy(l => l.From))
            sb.Append($"{RPad(866 + l.From, 6)}{RPad(866 + l.From, 5)} VTY              -    -      -    -  {Pad(l.AccessClassIn ?? "-", 4)}   {H(d.Name) % 20,2}       0     0/0       -\n");
        c.W(sb.ToString());
    }

    public static void Sessions(CmdCtx c)
    {
        var t = c.T;
        if (t.Remote == null || t.Remote.Closed) { c.Wl("% No connections open"); return; }
        c.W($"Conn Host                Address             Byte  Idle Conn Name\n*   1 {Pad(t.Remote.Dev.Hostname, 20)}{Pad((t.Remote as IosSession)?.FromTarget ?? "", 20)}   0     0 {t.Remote.Dev.Hostname}\n");
    }

    public static void Privilege(CmdCtx c) => c.Wl($"Current privilege level is {c.T.Priv}");

    public static void TerminalInfo(CmdCtx c)
    {
        var t = c.T;
        c.W($"Line {(t.IsConsole ? "0, Location: \"\", Type: \"\"" : $"{866 + t.VtyNo}, Location: \"\", Type: \"XTERM\"")}\nLength: {t.TermLength} lines, Width: {t.TermWidth} columns\nBaud rate (TX/RX) is 9600/9600, no parity, 1 stopbits, 8 databits\nStatus: PSI Enabled, Ready, Active{(t.IsConsole ? ", Automore On" : ", No Exit Banner")}\nCapabilities: none\nModem state: Ready\nSpecial Chars: Escape  Hold  Stop  Start  Disconnect  Activation\n                ^^x    none   -     -       none         \nTimeouts:      Idle EXEC    Idle Session   Modem Answer  Session   Dispatch\n               00:10:00        never                        none     not set\n                            Idle Session Disconnect Warning\n                              never \n                            Login-sequence User Response\n                             00:00:30\n                            Autoselect Initial Wait\n                              not set \nModem type is unknown.\nSession limit is not set.\nTime since activation: {Age(c.Net.Now - (t.LoginTime == default ? c.Net.Now : t.LoginTime))}\nEditing is enabled.\nHistory is enabled, history size is 20.\nDNS resolution in show commands is enabled\nFull user help is disabled\nAllowed input transports are none.\nAllowed output transports are ssh.\nPreferred transport is none.\nNo output characters are padded\nNo special data dispatching characters\n");
    }

    public static void History(CmdCtx c)
    {
        foreach (var h in c.T.History.TakeLast(10)) c.Wl("  " + h);
    }

    public static void Debugging(CmdCtx c)
    {
        var s = c.S;
        if (s == null || s.Debugs.Count == 0) { c.W(""); return; }
        var sb = new StringBuilder();
        foreach (var d in s.Debugs) sb.Append("  ").Append(IosExec.DebugOnText(d).Replace("\n", "\n  ")).Append('\n');
        c.W(sb.ToString());
    }

    // ======================= ハードウェア・その他 =======================
    public static void Inventory(CmdCtx c)
    {
        var d = c.Dev;
        var p = d.P;
        var sb = new StringBuilder();
        if (p.IsSwitch)
        {
            sb.Append($"NAME: \"c93xx Stack\", DESCR: \"c93xx Stack\"\nPID: {p.Pid}         , VID: V02  , SN: {d.Serial}\n\n");
            sb.Append($"NAME: \"Switch 1\", DESCR: \"{p.Family} {p.Pid[(p.Pid.IndexOf('-') + 1)..]}-port Switch\"\nPID: {p.Pid}         , VID: V02  , SN: {d.Serial}\n\n");
            sb.Append($"NAME: \"Switch 1 - Power Supply A\", DESCR: \"Switch 1 - Power Supply A\"\nPID: PWR-C1-715WAC-P   , VID: V02  , SN: DTN{H(d.Name) % 100000:D7}\n\n");
            if (p.Pid == "C9300-48P") sb.Append($"NAME: \"Switch 1 FRU Uplink Module 1\", DESCR: \"8x10G Uplink Module\"\nPID: C9300-NM-8X       , VID: V02  , SN: FOC{H(d.Name + "nm") % 100000000:D8}\n\n");
        }
        else sb.Append($"NAME: \"Chassis\", DESCR: \"Cisco {p.Pid} Chassis\"\nPID: {p.Pid}  , VID: V02  , SN: {d.Serial}\n\nNAME: \"Power Supply Module 0\", DESCR: \"250W AC Power Supply for Cisco C8300-1N1S\"\nPID: PWR-CC1-250WAC    , VID: V01  , SN: DTN{H(d.Name) % 100000:D7}\n\n");
        foreach (var i in d.Physical.Where(i => i.Transceiver != null).OrderBy(i => i.Type.Order).ThenBy(IosRun.SortKey))
            sb.Append($"NAME: \"{i.Name}\", DESCR: \"{MediaOf(i)}\"\nPID: {Pad(i.Transceiver, 18)}, VID: V01  , SN: AVD{H(i.Dev.Name + i.Name) % 100000000:D8}\n\n");
        c.W(sb.ToString());
    }

    public static void Switch(CmdCtx c)
    {
        var d = c.Dev;
        if (!d.P.IsSwitch) { c.Wl("% Invalid input detected at '^' marker."); return; }
        c.W($"Switch/Stack Mac Address : {d.BaseMac} - Local Mac Address\nMac persistency wait time: Indefinite\n                                             H/W   Current\nSwitch#   Role    Mac Address     Priority Version  State \n-------------------------------------------------------------\n*1       Active   {d.BaseMac}     1      V02     Ready               \n\n");
    }

    public static void Environment(CmdCtx c)
    {
        var d = c.Dev;
        int h = H(d.Name);
        c.W($"Number of Critical alarms:  0\nNumber of Major alarms:     0\nNumber of Minor alarms:     0\n\n Slot        Sensor          Current State       Reading        Threshold(Minor,Major,Critical,Shutdown)\n ----------  --------------  ---------------     ------------   ---------------------------------------\n 1           Temp: Inlet     Normal              {28 + h % 6} Celsius      (46 ,56 ,66 ,na)(Celsius)\n 1           Temp: Hotspot   Normal              {44 + h % 9} Celsius      (105,115,125,na)(Celsius)\n 1           PSU-A: Status   Normal              OK                  \n 1           FAN 1           Normal              {6400 + h % 900} RPM       \n");
    }

    public static void Cpu(CmdCtx c)
    {
        var d = c.Dev;
        int h = H(d.Name);
        bool storm = d.Op.StormVlans.Count > 0;
        int five = storm ? 99 : 3 + h % 6, one = storm ? 98 : 3 + h % 5;
        var sb = new StringBuilder($"CPU utilization for five seconds: {five}%/{(storm ? 88 : h % 2)}%; one minute: {one}%; five minutes: {(storm ? 93 : 4 + h % 4)}%\n PID Runtime(ms)     Invoked      uSecs   5Sec   1Min   5Min TTY Process \n");
        if (storm) sb.Append("   12   93847223     18293847       5130 71.35% 70.11% 69.40%   0 ARP Input        \n   15   23984723      9384723       2555 12.03% 12.51% 12.44%   0 PDU DISPATCHER   \n");
        sb.Append("    1          3          52         57  0.00%  0.00%  0.00%   0 Chunk Manager    \n    2       8842      127436         69  0.07%  0.05%  0.05%   0 Load Meter       \n   84      27412      394211         69  0.15%  0.11%  0.10%   0 IOSD ipc task    \n  233      10432      139213         74  0.07%  0.06%  0.05%   0 IP Input         \n  411      38124      562891         67  0.23%  0.19%  0.18%   0 Spanning Tree    \n");
        if (storm) sb.Append("\n(シミュレーター注記: ループ(ブロードキャスト・ストーム)で CPU 使用率が上がっています)\n");
        c.W(sb.ToString());
    }

    public static void Memory(CmdCtx c)
    {
        var mem = c.Dev.P.MemKb * 1024L;
        c.W($"                Head    Total(b)     Used(b)     Free(b)   Lowest(b)  Largest(b)\nProcessor  7F1E8A4010  {mem,11} {mem / 3,11} {mem - mem / 3,11} {mem / 2,11} {mem / 2 - 1024,11}\n lsmpi_io  7F1E28E1A8     6295128     6294304         824         824         412\n");
    }

    public static void License(CmdCtx c)
    {
        var p = c.Dev.P;
        c.W($"Account Information:\n  Smart Account: <none>\n  Virtual Account: <none>\n\nLicense Usage:\n  License                 Entitlement Tag               Count Status\n  -----------------------------------------------------------------------------\n  {Pad(p.LicenseLevel, 24)}({Pad(p.IsSwitch ? "C9300 Network Advan...)" : "C8K Network Advantage)", 29)}    1 IN USE\n  {Pad(p.LicenseLevel == "network-advantage" ? "dna-advantage" : "dna-essentials", 24)}({Pad("C9300 DNA Advantage)", 29)}    1 IN USE\n");
    }

    public static void Boot(CmdCtx c)
    {
        var d = c.Dev;
        c.W($"---------------------------\nSwitch 1\n---------------------------\nCurrent Boot Variables:\nBOOT variable = {d.P.SysImage};\n\nBoot Variables on next reload:\nBOOT variable = {d.P.SysImage};\nManual Boot = no\nEnable Break = yes\nBoot Mode = DEVICE\niPXE Timeout = 0\n");
    }

    public static void Redundancy(CmdCtx c)
    {
        var d = c.Dev;
        c.W($"Redundant System Information :\n------------------------------\n       Available system uptime = {Uptime(c.Net.Now - d.BootTime)}\nSwitchovers system experienced = 0\n              Standby failures = 0\n        Last switchover reason = none\n\n                 Hardware Mode = Simplex\n    Configured Redundancy Mode = {(d.P.IsSwitch ? "sso" : "Non-redundant")}\n     Operating Redundancy Mode = {(d.P.IsSwitch ? "sso" : "Non-redundant")}\n              Maintenance Mode = Disabled\n                Communications = Down      Reason: Failure\n\nCurrent Processor Information :\n-------------------------------\n               Active Location = slot 1\n        Current Software state = ACTIVE\n       Uptime in current state = {Uptime(c.Net.Now - d.BootTime)}\n                 Image Version = Cisco IOS Software [IOSXE], {ImageLine(d)}\n");
    }

    public static void PowerInline(CmdCtx c)
    {
        var d = c.Dev;
        if (d.P.Pid != "C9300-48P" && d.P.Pid != "C9200L-24P-4G") { c.Wl("% Invalid input detected at '^' marker."); return; }
        var one = c.A.If("if");
        var ports = d.Physical.Where(i => i.Type == IfTypes.IosGi && i.Num.Contains("/0/") && (one == null || i.Name == one.Canonical)).OrderBy(IosRun.SortKey).ToList();
        double used = 0;
        var rows = new StringBuilder();
        foreach (var i in ports)
        {
            bool pd = i.Op.PhyUp && i.PeerIface?.Dev.IsHost == false;
            string st = i.Cfg.PowerInlineNever == true ? "off" : pd ? "on" : "off";
            double w = pd ? 6.3 : 0;
            used += w;
            rows.Append($"{Pad(i.Short, 10)}{Pad(i.Cfg.PowerInlineNever == true ? "off" : "auto", 6)}{Pad(st, 11)}{RPad(w.ToString("0.0"), 5)}     {Pad(pd ? "Ieee PD" : "n/a", 20)}{Pad(pd ? "3" : "n/a", 6)}{RPad("30.0", 5)}\n");
        }
        var sb = new StringBuilder($"\nModule   Available     Used     Remaining\n          (Watts)     (Watts)    (Watts) \n------   ---------   --------   ---------\n1           {(d.P.Pid == "C9300-48P" ? "445.0" : "370.0")}     {used,7:0.0}       {(d.P.Pid == "C9300-48P" ? 445.0 : 370.0) - used,5:0.0}\nInterface Admin  Oper       Power   Device              Class Max\n                            (Watts)                            \n--------- ------ ---------- ------- ------------------- ----- ----\n");
        sb.Append(rows);
        c.W(sb.ToString());
    }

    public static void Vrf(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder("  Name                             Default RD            Protocols   Interfaces\n");
        foreach (var v in d.Cfg.Vrfs.Values)
            sb.Append($"  {Pad(v.Name, 33)}{Pad(v.Rd ?? "<not set>", 22)}{Pad(string.Join(",", new[] { v.Ipv4Af ? "ipv4" : null, v.Ipv6Af ? "ipv6" : null }.Where(x => x != null)), 12)}{string.Join(" ", d.Live.Where(i => i.Cfg.Vrf == v.Name).Select(i => i.Short))}\n");
        c.W(sb.ToString());
    }

    public static void PolicyMap(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        var ifr = c.A.If("if");
        if (ifr != null)
        {
            var i = IosCli.IfOf(d, ifr);
            if (i == null) return;
            foreach (var (dir, pm) in new[] { ("input", i.Cfg.SvcPolicyIn), ("output", i.Cfg.SvcPolicyOut) })
            {
                if (pm == null || !d.Cfg.PolicyMaps.TryGetValue(pm, out var p)) continue;
                sb.Append($" {i.Name} \n\n  Service-policy {dir}: {pm}\n\n");
                foreach (var cl in p.Classes)
                {
                    long pk = Counters(i, c.Net).OutP / (cl.Name == "class-default" ? 2 : 10);
                    sb.Append($"    Class-map: {cl.Name} ({(d.Cfg.ClassMaps.TryGetValue(cl.Name, out var cm) ? cm.MatchType : "match-any")})  \n      {pk} packets\n");
                    if (cm != null) foreach (var m in cm.Lines) sb.Append($"      Match: {m.Replace("match ", "")} \n");
                    else sb.Append("      Match: any \n");
                    foreach (var l in cl.Lines) sb.Append($"      {l}\n");
                    sb.Append('\n');
                }
            }
            c.W(sb.ToString());
            return;
        }
        foreach (var p in d.Cfg.PolicyMaps.Values)
        {
            sb.Append($"  Policy Map {p.Name}\n");
            foreach (var cl in p.Classes) { sb.Append($"    Class {cl.Name}\n"); foreach (var l in cl.Lines) sb.Append($"      {l}\n"); }
        }
        c.W(sb.ToString());
    }

    public static void ClassMap(CmdCtx c)
    {
        var sb = new StringBuilder();
        foreach (var cm in c.Dev.Cfg.ClassMaps.Values)
        {
            sb.Append($" Class Map {cm.MatchType} {cm.Name} (id {H(cm.Name) % 20})\n");
            foreach (var l in cm.Lines) sb.Append($"   Match {l.Replace("match ", "")} \n");
            sb.Append('\n');
        }
        c.W(sb.ToString());
    }

    public static void Hosts(CmdCtx c)
    {
        var d = c.Dev;
        c.W($"Default domain is {d.Cfg.DomainName ?? "not set"}\nName/address lookup uses {(d.Cfg.DomainLookup ? "domain service" : "static mappings")}\nName servers are {(d.Cfg.NameServers.Count > 0 ? string.Join(", ", d.Cfg.NameServers) : "255.255.255.255")}\n\nCodes: UN - unknown, EX - expired, OK - OK, ?? - revalidate\n       temp - temporary, perm - permanent\n       NA - Not Applicable None - Not defined\n\nHost                      Port  Flags      Age Type   Address(es)\n");
    }

    public static void Platform(CmdCtx c)
    {
        var d = c.Dev;
        c.W($"Switch  Ports    Model                Serial No.   MAC address     Hw Ver.       Sw Ver. \n------  -----   ---------             -----------  --------------  -------       --------\n 1       {d.Physical.Count(),-7} {Pad(d.P.Pid, 21)} {Pad(d.Serial, 12)} {d.BaseMac}  V02           {d.P.SwLabel}      \nSwitch/Stack Mac Address : {d.BaseMac} - Local Mac Address\nMac persistency wait time: Indefinite\n");
    }

    public static void Snmp(CmdCtx c)
    {
        var d = c.Dev;
        var sb = new StringBuilder();
        var loc = d.Cfg.SnmpLines.FirstOrDefault(l => l.StartsWith("snmp-server location "))?["snmp-server location ".Length..];
        var con = d.Cfg.SnmpLines.FirstOrDefault(l => l.StartsWith("snmp-server contact "))?["snmp-server contact ".Length..];
        sb.Append($"Chassis: {d.Serial}\n{(con != null ? "Contact: " + con + "\n" : "")}{(loc != null ? "Location: " + loc + "\n" : "")}0 SNMP packets input\n    0 Bad SNMP version errors\n    0 Unknown community name\n    0 Illegal operation for community name supplied\n    0 Encoding errors\n    0 Number of requested variables\n    0 Number of altered variables\n    0 Get-request PDUs\n    0 Get-next PDUs\n    0 Set-request PDUs\n    0 Input queue packet drops (Maximum queue size 1000)\n0 SNMP packets output\n    0 Too big errors (Maximum packet size 1500)\n    0 No such name errors\n    0 Bad values errors\n    0 General errors\n    0 Response PDUs\n    0 Trap PDUs\n");
        foreach (var l in d.Cfg.SnmpLines.Where(l => l.StartsWith("snmp-server community ")))
        {
            var parts = l.Split(' ');
            sb.Append($"\nCommunity name: {parts[2]}\nCommunity Index: {parts[2]}\nCommunity SecurityName: {parts[2]}\nstorage-type: nonvolatile\t active\taccess-list: {(parts.Length > 4 ? parts[4] : "")}\n");
        }
        c.W(sb.ToString());
    }
}
