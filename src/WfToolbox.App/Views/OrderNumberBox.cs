using System.Windows;
using System.Windows.Controls;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace WfToolbox.App.Views;

public sealed class OrderNumberBox : System.Windows.Controls.TextBox
{
    public int Maximum { get; set; } = 9999;

    public OrderNumberBox()
    {
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(Step));
    }

    private void Step(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not ButtonBase { Tag: string tag } || tag is not ("+" or "-")) return;
        if (!int.TryParse(Text, out var value) && !string.IsNullOrWhiteSpace(Text)) return;
        Text = Math.Clamp((long)value + (tag == "+" ? 1 : -1), 1, Maximum).ToString();
        CaretIndex = Text.Length;
        e.Handled = true;
    }
}
