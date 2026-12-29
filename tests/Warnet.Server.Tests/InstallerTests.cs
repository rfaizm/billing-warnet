using Microsoft.Data.Sqlite;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 11 part 2: setup rules that can be tested without changing Windows.
public class InstallerTests
{
    [Theory]
    [InlineData("192.168.1.10", true)]
    [InlineData(" 10.0.0.5 ", true)]
    [InlineData("172.16.3.200", true)]
    [InlineData("192.168.1", false)]
    [InlineData("192.168.1.256", false)]
    [InlineData("192.168.01.10", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("192.168.1.10:5000", false)]
    public void Server_ip_is_checked(string ip, bool ok) => Assert.Equal(ok, AgentInstallRules.ServerIpError(ip) is null);

    [Fact]
    public void Versions_compare_by_number()
    {
        Assert.Equal(0, AppVersion.Compare("1.0.0", "1.0"));
        Assert.True(AppVersion.Compare("1.0.10", "1.0.9") > 0);
        Assert.True(AppVersion.Compare("0.9.0", "1.0.0") < 0);
        Assert.Equal(0, AppVersion.Compare("1.2.3+abc", "1.2.3"));
        Assert.True(AppVersion.Compare(null, "1.0.0") < 0);
        Assert.Matches(@"^\d+\.\d+\.\d+$", AppVersion.Text);
    }

    [Fact]
    public void Pc_card_flags_another_agent_version()
    {
        PcCard Card(string? v) => new(1, 1, 1, "Regular", SeatClass.Regular, PcStatus.Kosong, null, 0, 0, null, AgentVersion: v);
        Assert.False(Card(null).VersionDiffers);
        Assert.False(Card(AppVersion.Text).VersionDiffers);
        Assert.True(Card("0.0.1").VersionDiffers);
    }

    [Fact]
    public void Real_power_actions_only_on_an_installed_pc()
    {
        Assert.True(AgentInstallRules.IsInstalledCustomerPc(AgentInstallRules.MarkerText + "\n2026-12-29", runningAsService: true));
        Assert.False(AgentInstallRules.IsInstalledCustomerPc(AgentInstallRules.MarkerText, runningAsService: false));   // dev window
        Assert.False(AgentInstallRules.IsInstalledCustomerPc(null, runningAsService: true));                              // Sandbox dev service
        Assert.False(AgentInstallRules.IsInstalledCustomerPc("something else", runningAsService: true));
    }

    [Fact]
    public void Lock_down_uses_disable_cmd_2_and_only_the_pelanggan_hive()
    {
        Assert.All(AgentInstallRules.PelangganPolicies, v => Assert.Equal(RegValue.Pelanggan, v.Hive));
        Assert.Equal("2", AgentInstallRules.PelangganPolicies.Single(v => v.Name == "DisableCMD").Value);
        var machine = AgentInstallRules.MachineSettings("PC-07");
        Assert.Null(machine.Single(v => v.Name == "DefaultPassword").Value);   // never a plain-text password
        Assert.Equal(AgentInstallRules.KioskUser, machine.Single(v => v.Name == "DefaultUserName").Value);
    }

    private sealed class FakeRegistry : IRegistryStore
    {
        public Dictionary<string, RegValue> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        private static string K(string h, string k, string n) => $"{h}\\{k}\\{n}";
        public RegValue Read(string h, string k, string n) => Values.TryGetValue(K(h, k, n), out var v) ? v : RegValue.Absent(h, k, n);
        public void Write(RegValue v) => Values[K(v.Hive, v.Key, v.Name)] = v;
        public void Delete(string h, string k, string n) => Values.Remove(K(h, k, n));
    }

    [Fact]
    public void Undo_puts_back_exactly_the_old_values()
    {
        var reg = new FakeRegistry();
        const string winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
        reg.Write(new RegValue(RegValue.Machine, winlogon, "AutoAdminLogon", "0", RegValue.StringKind));
        reg.Write(new RegValue(RegValue.Machine, winlogon, "DefaultPassword", "old-plain", RegValue.StringKind));
        reg.Write(new RegValue(RegValue.Pelanggan, @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableTaskMgr", "0", RegValue.DwordKind));
        var before = reg.Values.ToDictionary(x => x.Key, x => x.Value);
        var saves = 0;

        var journal = new UndoJournal();
        journal.Apply(reg, AgentInstallRules.PelangganPolicies, () => saves++);
        journal.Apply(reg, AgentInstallRules.MachineSettings("PC-07"), () => saves++);
        Assert.Equal("1", reg.Read(RegValue.Machine, winlogon, "AutoAdminLogon").Value);
        Assert.Null(reg.Read(RegValue.Machine, winlogon, "DefaultPassword").Value);   // plain text removed
        Assert.Equal(journal.Before.Count, saves);                                       // written down before each change

        // Upgrade: applied again, the FIRST old values stay in the journal.
        var again = UndoJournal.FromJson(journal.ToJson());
        again.Apply(reg, AgentInstallRules.MachineSettings("PC-07"));
        Assert.Equal("0", again.Before.Single(b => b.Name == "AutoAdminLogon").Value);

        again.Restore(reg);
        Assert.Equal(before.Count, reg.Values.Count);
        foreach (var (k, v) in before) Assert.Equal(v, reg.Values[k]);
        Assert.Empty(again.Before);
    }

    [Fact]
    public void Undo_one_hive_at_a_time()
    {
        var reg = new FakeRegistry();
        var journal = new UndoJournal();
        journal.Apply(reg, AgentInstallRules.PelangganPolicies);
        journal.Apply(reg, AgentInstallRules.MachineSettings("PC-07"));
        journal.Restore(reg, RegValue.Machine);
        Assert.DoesNotContain(reg.Values.Values, v => v.Hive == RegValue.Machine);
        Assert.Contains(reg.Values.Values, v => v.Hive == RegValue.Pelanggan);
        Assert.All(journal.Before, b => Assert.Equal(RegValue.Pelanggan, b.Hive));
    }

    [Fact]
    public void Upgrade_copy_only_when_database_changes_wait_on_an_existing_database()
    {
        Assert.True(BackupService.NeedsUpgradeCopy(1, anyApplied: true));
        Assert.False(BackupService.NeedsUpgradeCopy(0, anyApplied: true));
        Assert.False(BackupService.NeedsUpgradeCopy(20, anyApplied: false));   // brand-new database
    }

    [Fact]
    public void Upgrade_copy_is_a_readable_plain_file()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "warnet-up-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var db = Path.Combine(folder, "warnet.db");
            using (var c = new SqliteConnection($"Data Source={db};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE t(x); INSERT INTO t VALUES (42);";
                cmd.ExecuteNonQuery();
            }
            var copy = BackupService.CopyBeforeUpgrade(db, new DateTime(2026, 12, 29, 10, 0, 0));
            var second = BackupService.CopyBeforeUpgrade(db, new DateTime(2026, 12, 29, 10, 0, 0));
            Assert.NotNull(copy);
            Assert.NotEqual(copy, second);
            Assert.EndsWith(@"sebelum-upgrade\warnet-sebelum-upgrade-20261229-1000.db", copy);
            using var r = new SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False");
            r.Open();
            using var q = r.CreateCommand();
            q.CommandText = "SELECT x FROM t";
            Assert.Equal(42L, q.ExecuteScalar());
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); }
    }
}
