using System.Text.RegularExpressions;
using GlassRea.Core.Alerts;
using GlassRea.Core.Localization;
using GlassRea.Core.Protocol;
using GlassRea.Core.Usage;

namespace GlassRea.Tests;

public class LocalizationTests
{
    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "GlassRea.slnx")))
            dir = Path.GetDirectoryName(dir) ?? throw new InvalidOperationException("Repository root not found.");
        return dir;
    }

    [Fact]
    public void BuiltInSimplifiedChinesePackCoversEveryReferencedKey()
    {
        var pack = Strings.LoadEmbedded(Strings.SimplifiedChinese);
        Assert.NotEmpty(pack);
        var srcDir = Path.Combine(RepoRoot(), "src");
        var keyPattern = new Regex(@"Strings\.(?:T|F)\(\s*""([a-zA-Z0-9._-]+)""");
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match m in keyPattern.Matches(File.ReadAllText(file)))
            {
                var key = m.Groups[1].Value;
                if (!pack.TryGetValue(key, out var val) || string.IsNullOrWhiteSpace(val))
                    missing.Add($"{Path.GetRelativePath(srcDir, file)}: {key}");
            }
        }
        Assert.Empty(missing);
    }

    [Fact]
    public void BuiltInSimplifiedChinesePackHasNoEmDashesAndValidFormatStrings()
    {
        var pack = Strings.LoadEmbedded(Strings.SimplifiedChinese);
        foreach (var (key, value) in pack)
        {
            Assert.DoesNotContain('\u2014', value);
            if (value.Contains('{'))
            {
                var formatted = string.Format(System.Globalization.CultureInfo.InvariantCulture, value, "A", "B", "C", "D");
                Assert.False(string.IsNullOrWhiteSpace(formatted), $"Empty formatted output for {key}");
            }
        }
    }

    [Theory]
    [InlineData("zh-CN", Strings.SimplifiedChinese)]
    [InlineData("zh-SG", Strings.SimplifiedChinese)]
    [InlineData("zh-Hans", Strings.SimplifiedChinese)]
    [InlineData("zh", Strings.SimplifiedChinese)]
    [InlineData("en-US", Strings.English)]
    [InlineData("fr-FR", Strings.English)]
    [InlineData("", Strings.English)]
    public void SystemCultureMapsToExpectedBuiltInLanguage(string culture, string expected)
    {
        Assert.Equal(expected, Strings.FromSystemCulture(culture));
    }

    [Fact]
    public void SimplifiedChineseAlertsPermissionsLabelsAndHistoryFormatCleanly()
    {
        using var _ = Strings.Scoped(Strings.SimplifiedChinese);
        Assert.True(Strings.IsChinese);
        Assert.False(Strings.IsEnglish);

        // Alerts & approved terminology (提醒, 忘记, 私有地址)
        var (appTitle, appBody) = AlertText.NewApp("Spotify", @"C:\Apps\Spotify.exe");
        Assert.Equal("Spotify 首次联网", appTitle);
        Assert.Contains("防火墙", appBody);
        Assert.Contains(@"C:\Apps\Spotify.exe", appBody);

        var (addrTitle, addrBody) = AlertText.DeviceNewAddress("iPhone", "192.168.1.9", "AA:BB");
        Assert.Contains("私有地址", addrTitle);
        Assert.Contains("忘记它", addrBody);

        Assert.Equal("2 小时 5 分钟", AlertText.Span(2 * 3600 + 5 * 60));
        var (limitTitle, limitBody) = AlertText.Limit("Monthly", 100, 51L << 30, 50L << 30, 31);
        Assert.Equal("已达到每月流量限额", limitTitle);
        Assert.Contains("51 GB", limitBody);
        Assert.Contains("31 日", limitBody);
        Assert.DoesNotContain('\u2014', limitBody);

        // Permissions
        foreach (var f in PermissionKeys.All)
        {
            Assert.NotEqual(f.ToString(), PermissionText.Title(f));
            Assert.Contains("已关闭", PermissionText.OffTitle(f));
            Assert.False(string.IsNullOrWhiteSpace(PermissionText.OffBody(f)));
        }

        // Device & network labels
        Assert.Equal("私有地址设备", DeviceLabel.For(new DeviceInfo("AA", "1.1.1.1", null, true, false, false, 0, 0)));
        Assert.Equal("Samsung 手机", DeviceLabel.What(new DeviceInfo("AA", "1.1.1.1", null, false, false, false, 0, 0, Vendor: "Samsung", Kind: DeviceKinds.Phone)));
        Assert.Equal("有线网络", NetworkKinds.Display(NetworkKinds.Wired));
        Assert.Equal("未知网络", NetworkLabel.For(new NetworkInfo(NetworkLabel.Unknown, "", null, null, 0, 0)));

        // Cycle & Firewall terms
        Assert.Equal("15 日", Cycle.Ordinal(15));
        Assert.Equal("周一", Cycle.WeekdayDisplay(DayOfWeek.Monday));
        Assert.Equal("允许", Strings.T("firewall.online", "Online"));
        Assert.Equal("已阻止", Strings.T("firewall.blocked", "Blocked"));
        Assert.Equal("提醒", Strings.T("nav.alerts", "Alerts"));

        // SRUM persisted English status maps cleanly to Chinese
        Assert.Equal("等待导入", Strings.HistoryStatus("pending"));
        Assert.Equal("正在导入 Windows 历史记录...", Strings.HistoryStatus("Importing Windows history..."));
        Assert.Equal("已导入（Windows 中无更早历史记录）", Strings.HistoryStatus("Imported: Windows had no earlier history"));
        Assert.Equal("已导入：42 个应用，起始于 2026-10-01", Strings.HistoryStatus("Imported: 42 apps, history from 2026-10-01"));
        Assert.Equal("导入失败：access denied", Strings.HistoryStatus("Failed: access denied"));
    }

    [Fact]
    public void ExternalLanguagePackOverridesBuiltInAndAppearsInAvailableList()
    {
        var temp = Path.Combine(Path.GetTempPath(), "GlassRea-LangTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            File.WriteAllText(Path.Combine(temp, "zh-Hans.json"), """{ "nav.alerts": "自定义提醒" }""");
            File.WriteAllText(Path.Combine(temp, "ja.json"), """{ "_meta": { "name": "日本語" }, "nav.overview": "概要" }""");

            var options = Strings.Available(temp);
            Assert.Contains(options, o => o.Code == "ja" && o.Name == "日本語");

            using (Strings.Scoped(Strings.SimplifiedChinese, temp))
            {
                Assert.Equal("自定义提醒", Strings.T("nav.alerts", "Alerts"));
                Assert.Equal("概览", Strings.T("nav.overview", "Overview"));
            }

            using (Strings.Scoped("ja", temp))
            {
                Assert.Equal("概要", Strings.T("nav.overview", "Overview"));
                Assert.Equal("Apps", Strings.T("nav.apps", "Apps")); // missing key falls back to English
            }
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ReadSavedChoiceReadsLanguageFromPreferencesAndFallsBackToAuto()
    {
        var temp = Path.Combine(Path.GetTempPath(), "GlassRea-PrefTest-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.Equal(Strings.Auto, Strings.ReadSavedChoice(temp));
            File.WriteAllText(temp, """{"Language":"zh-Hans"}""");
            Assert.Equal("zh-Hans", Strings.ReadSavedChoice(temp));
            File.WriteAllText(temp, "not json");
            Assert.Equal(Strings.Auto, Strings.ReadSavedChoice(temp));
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }
}
