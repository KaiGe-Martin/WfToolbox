using System.Windows;
using WfToolbox.App.Views;
using WpfApp = System.Windows.Application;

namespace WfToolbox.App.Services;

public sealed record ThemeDescriptor(string Id, string Name, string Subtitle, string PreviewAccentHex, string PreviewBgHex, bool IsLight);

public static class ThemeManager
{
    public const string LinearId = "linear";
    public const string OrokinId = "orokin";
    public const string PorcelainId = "porcelain";
    public const string DuskId = "dusk";

    public static readonly IReadOnlyList<ThemeDescriptor> AvailableThemes =
    [
        new(LinearId, "星际极简", "中性深炭 · 极净边线 · 冷青点缀", "#38BDF8", "#0B0C0F", false),
        new(OrokinId, "奥罗金雅境", "温润曜石暖黑 · 哑光香槟金", "#D7B46A", "#0D0D0F", false),
        new(PorcelainId, "暖纸白", "米白底 · 暖灰字 · 松石绿", "#195C61", "#EFECE4", true),
        new(DuskId, "暮色棕", "深暖灰底 · 米色字 · 浅青绿", "#91D3C9", "#373430", false)
    ];

    public static string CurrentThemeId { get; private set; } = LinearId;
    public static bool IsLightTheme => string.Equals(CurrentThemeId, PorcelainId, StringComparison.OrdinalIgnoreCase);

    public static event Action<string>? ThemeChanged;

    public static string NormalizeId(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        OrokinId => OrokinId,
        PorcelainId => PorcelainId,
        DuskId => DuskId,
        _ => LinearId
    };

    private static string ResolveDictionaryPath(string themeId) => themeId switch
    {
        OrokinId => "Views/Themes/Theme.Orokin.xaml",
        PorcelainId => "Views/Themes/Theme.Porcelain.xaml",
        DuskId => "Views/Themes/Theme.Dusk.xaml",
        _ => "Views/Themes/Theme.Linear.xaml"
    };

    public static void ApplyTheme(string? themeId)
    {
        string normalized = NormalizeId(themeId);
        CurrentThemeId = normalized;

        var app = WpfApp.Current;
        if (app == null) return;

        var uri = new Uri($"pack://application:,,,/WfToolbox;component/{ResolveDictionaryPath(normalized)}", UriKind.Absolute);
        var nextDict = new ResourceDictionary { Source = uri };

        var merged = app.Resources.MergedDictionaries;
        int existingIndex = -1;
        for (int i = 0; i < merged.Count; i++)
        {
            var src = merged[i].Source?.OriginalString ?? "";
            if (src.Contains("Views/Themes/Theme.", StringComparison.OrdinalIgnoreCase))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
            merged[existingIndex] = nextDict;
        else
            merged.Insert(0, nextDict);

        foreach (Window win in app.Windows)
        {
            if (win is MainWindow)
                Win11BackdropHelper.ApplyMicaWindow(win, Win11BackdropHelper.DWMSBT_MAINWINDOW_MICA, isLight: IsLightTheme);
        }

        ThemeChanged?.Invoke(normalized);
    }
}
