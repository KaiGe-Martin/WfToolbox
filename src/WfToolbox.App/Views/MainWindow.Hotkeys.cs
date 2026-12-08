using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private static string KeyLabel(string key) => string.IsNullOrWhiteSpace(key) ? "未绑定" : key;

    private void ShortcutOptions_Loaded(object sender, RoutedEventArgs e)
    {
        if (ShortcutOptions.Children.Count > 0) return;
        var feedback = new TextBlock { Text="点击输入框后按组合键，按退格键可清空。", Margin=new Thickness(0,0,0,8) };
        ShortcutOptions.Children.Add(feedback);
        foreach (var (label, read, write) in new (string, Func<string>, Action<string>)[]
        {
            ("通用框选查价（物品或紫卡）", () => _settings.ScreenQuoteHotkey, value => _settings.ScreenQuoteHotkey=value),
            ("专用紫卡框选", () => _settings.RivenQuoteHotkey, value => _settings.RivenQuoteHotkey=value),
            ("Wiki 出处查询", () => _settings.WikiHotkey, value => _settings.WikiHotkey=value),
            ("显示或隐藏迷你悬浮条", () => _settings.MiniBarHotkey, value => _settings.MiniBarHotkey=value)
        })
        {
            var row = new DockPanel { Margin=new Thickness(0,3,0,3) };
            var clear = new Button { Content="清空", Style=(Style)FindResource("PillBtn"), Margin=new Thickness(6,0,0,0) };
            DockPanel.SetDock(clear,Dock.Right);
            var input = new TextBox { Text=KeyLabel(read()), Width=146, IsReadOnly=true, Style=(Style)FindResource("DarkInput") };
            DockPanel.SetDock(input,Dock.Right);
            row.Children.Add(clear);
            row.Children.Add(input);
            row.Children.Add(new TextBlock { Text=label, VerticalAlignment=VerticalAlignment.Center });
            ShortcutOptions.Children.Add(row);

            void Change(string key)
            {
                var previous=read();
                write(key);
                if (!_rebindHotkeys())
                {
                    write(previous);
                    feedback.Text="该组合键已重复设置或被占用。";
                    return;
                }
                AppPaths.SaveSettings(_settings);
                input.Text=KeyLabel(read());
                feedback.Text="快捷键已保存。";
                RefreshSideHotkeysHint();
            }

            clear.Click+=(_,_)=>Change("");
            input.PreviewKeyDown+=(_,args)=>
            {
                if (args.Key==System.Windows.Input.Key.Tab) return;
                args.Handled=true;
                if (HotkeyHelper.TryFormatFromKeyEvent(args,out var key)) Change(key);
            };
        }
    }
}
