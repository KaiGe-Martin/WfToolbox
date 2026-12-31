using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public sealed class ThemeManagerTests
{
    [Theory]
    [InlineData(null, ThemeManager.LinearId)]
    [InlineData("", ThemeManager.LinearId)]
    [InlineData("unknown", ThemeManager.LinearId)]
    [InlineData("LINEAR", ThemeManager.LinearId)]
    [InlineData("orokin", ThemeManager.OrokinId)]
    [InlineData("Orokin", ThemeManager.OrokinId)]
    [InlineData("porcelain", ThemeManager.PorcelainId)]
    [InlineData("PORCELAIN", ThemeManager.PorcelainId)]
    [InlineData("dusk", ThemeManager.DuskId)]
    [InlineData(" DUSK ", ThemeManager.DuskId)]
    public void NormalizeId_MapsValidAndFallbackThemes(string? input, string expected)
    {
        Assert.Equal(expected, ThemeManager.NormalizeId(input));
    }

    [Fact]
    public void AvailableThemes_AreRegisteredWithUniqueIdsAndDisplayNames()
    {
        Assert.Equal(4, ThemeManager.AvailableThemes.Count);
        Assert.Equal(4, ThemeManager.AvailableThemes.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("暖纸白", Assert.Single(ThemeManager.AvailableThemes, t => t.IsLight).Name);
        Assert.Contains(ThemeManager.AvailableThemes, t => t.Id == ThemeManager.DuskId && t.Name == "暮色棕" && !t.IsLight);
        Assert.All(ThemeManager.AvailableThemes, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Id));
            Assert.False(string.IsNullOrWhiteSpace(t.Name));
            Assert.False(string.IsNullOrWhiteSpace(t.Subtitle));
        });
    }

    [Fact]
    public void AppSettings_UiLayoutAndThemeDefaults_RoundTripCleanly()
    {
        var defaults = new AppSettings();
        Assert.Equal(ThemeManager.LinearId, defaults.ThemeId);
        Assert.True(defaults.NavExpanded);
        Assert.False(defaults.InventoryCompactView);
        Assert.False(defaults.MasteryCompactView);
        Assert.False(defaults.RelicCompactView);
        Assert.Equal("focus", defaults.HomeTaskCategory);

        defaults.ThemeId = ThemeManager.PorcelainId;
        defaults.NavExpanded = false;
        defaults.InventoryCompactView = true;
        defaults.MasteryCompactView = true;
        defaults.RelicCompactView = true;
        defaults.HomeTaskCategory = "1999";

        var json = JsonSerializer.Serialize(defaults);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.Equal(ThemeManager.PorcelainId, restored!.ThemeId);
        Assert.False(restored.NavExpanded);
        Assert.True(restored.InventoryCompactView);
        Assert.True(restored.MasteryCompactView);
        Assert.True(restored.RelicCompactView);
        Assert.Equal("1999", restored.HomeTaskCategory);
    }
}
