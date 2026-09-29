using CiscoSim.Engine;

namespace CiscoSim.Tests;

public class PasswordTests
{
    [Fact]
    public void Type7_KnownVector() => Assert.Equal("cisco", CiscoPassword.Decode7("0822455D0A16"));

    [Fact]
    public void Type7_RoundTrip() => Assert.Equal("Cisco123!", CiscoPassword.Decode7(CiscoPassword.Encode7("Cisco123!", 5)));

    [Fact]
    public void Type9_Deterministic()
    {
        var h = CiscoPassword.Hash9("Cisco123!", "abcdefghijklmn");
        Assert.True(CiscoPassword.Verify("9", h, "Cisco123!"), h);
    }

    [Fact]
    public void SeedUserCanLogin()
    {
        var lab = new LabContext();
        var d = lab["HQ-ACC-01"];
        Assert.True(d.Cfg.Users.ContainsKey("netadmin"), string.Join(",", d.Cfg.Users.Keys));
        var u = d.Cfg.Users["netadmin"];
        Assert.True(CiscoPassword.Verify(u.SecretType, u.Hash, "Cisco123!"), u.SecretType + " " + u.Hash);
    }

    [Fact]
    public void Sha256CryptKnownVector()
    {
        // OpenSSL 3.5 の openssl passwd -5 -salt saltstring "Hello world!" と同じ値(NX-OS の username ... password 5 と同じ形式)
        Assert.Equal("$5$saltstring$5B8vYYiY.CVt1RlTTf8KbXBH3hsxY/GNooZaBBGWEc5", CiscoPassword.Sha256Crypt("Hello world!", "saltstring"));
        Assert.True(CiscoPassword.Verify("5", "$5$saltstring$5B8vYYiY.CVt1RlTTf8KbXBH3hsxY/GNooZaBBGWEc5", "Hello world!"));
    }
}
