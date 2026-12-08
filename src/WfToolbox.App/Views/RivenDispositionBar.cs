using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ProgressBar = System.Windows.Controls.ProgressBar;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public sealed class RivenDispositionBar : ProgressBar
{
    private static readonly Brush Purple = CreateBrush(0xC4, 0x95, 0xFF);
    private static readonly Brush Green = CreateBrush(0x4A, 0xDE, 0x80);
    private static readonly Brush Orange = CreateBrush(0xFB, 0x92, 0x3C);
    private static readonly Brush Red = CreateBrush(0xF8, 0x71, 0x71);

    public RivenDispositionBar()
    {
        Maximum = RivenWeaponEntry.UnifiedDisposition;
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        Foreground = newValue switch
        {
            > 1.0 => Purple,
            >= 0.8 => Green,
            >= 0.5 => Orange,
            _ => Red
        };
    }

    private static Brush CreateBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
