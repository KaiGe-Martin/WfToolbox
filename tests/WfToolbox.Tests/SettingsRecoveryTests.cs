using System.IO;
using WfToolbox.App.Models;
using Xunit;

namespace WfToolbox.Tests;

public class SettingsRecoveryTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
    private string FileName => Path.Combine(_dir.FullName, "settings.json");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OldOrionFavoriteSurvivesCatalogMerge(bool both)
    {
        const string sirius = "/Lotus/Powersuits/SiriusOrion/SiriusSuit";
        var settings = AppSettings.CreateDefault();
        Assert.Empty(settings.MacroProfiles);
        settings.MasteryFavorites = ["first", "/Lotus/Powersuits/SiriusOrion/OrionSuit"];
        if (both) settings.MasteryFavorites.Add(sirius);
        settings.ManualCraftCheckedKeys.Add("checked");
        AppPaths.SaveSettings(settings, FileName);
        var result = AppPaths.LoadSettings(FileName, out var notice);
        Assert.Null(notice);
        Assert.Equal(new[] { "first", sirius }, result.MasteryFavorites);
        Assert.Contains("checked", result.ManualCraftCheckedKeys);
    }

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void EmptyProfilesAndExistingPreferencesSurviveBackupRecovery()
    {
        var settings = AppSettings.CreateDefault();
        settings.MacroProfiles.Clear();
        settings.DropSearchHotkey = "Ctrl+Alt+J";
        settings.BountyWatch.Regions = ["TauFornaxSyndicate"];
        settings.WeeklyExchanges = ["2026-12-07/catulast/aya", "2026-12-07/bird3/shard"];
        AppPaths.SaveSettings(settings, FileName);
        AppPaths.SaveSettings(AppSettings.CreateDefault(), FileName);
        File.WriteAllText(FileName, "{");
        var result = AppPaths.LoadSettings(FileName, out var notice);
        Assert.Contains("恢复", notice);
        Assert.Equal("{", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir.FullName, "*.corrupt-*"))));
        Assert.Empty(result.MacroProfiles);
        Assert.Contains("TauFornaxSyndicate", result.BountyWatch.Regions);
        Assert.Contains("2026-12-07/bird3/shard", result.WeeklyExchanges);
        Assert.Contains("2026-12-07/catulast/aya-10", result.WeeklyExchanges);
        Assert.Equal(4, result.WeeklyExchanges.Count);
        Assert.Equal("Ctrl+Alt+J", AppPaths.LoadSettings(FileName, out notice).DropSearchHotkey);
        Assert.Null(notice);
    }

    [Fact]
    public void FailedReplaceDoesNotDamageTheCurrentFile()
    {
        var settings = AppSettings.CreateDefault();
        settings.DropSearchHotkey = "Alt+G";
        AppPaths.SaveSettings(settings, FileName);
        using (File.Open(FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => AppPaths.SaveSettings(AppSettings.CreateDefault(), FileName));
        Assert.Empty(Directory.GetFiles(_dir.FullName, "*.tmp"));
        Assert.Equal("Alt+G", AppPaths.LoadSettings(FileName, out _).DropSearchHotkey);
    }
}
