using System.IO;
using System.Net.WebSockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public partial class MarketOrdersView
{
    private Services.MarketPresence? _presence;
    private bool _changingPresence;
    private static readonly (string Value, string Label)[] StatusChoices =
        [("online", "在线"), ("ingame", "游戏中"), ("invisible", "隐身")];

    private void RefreshPresenceLabel()
    {
        PresenceButton.Visibility = Connected ? Visibility.Visible : Visibility.Collapsed;
        if (!Connected) return;
        string label = StatusChoices.FirstOrDefault(s => s.Value == _presence?.Status).Label ??
            (_presence?.Status == "offline" ? "离线" : "状态待连接");
        PresenceLabel.Text = $"{AccountName} · {label} ▾";
        PresenceButton.ToolTip = $"{AccountName} · {label}";
    }

    internal void StopPresence() => ResetPresence();

    private void ResetPresence()
    {
        var previous = _presence;
        _presence = null;
        previous?.Dispose();
    }

    private async Task ConnectPresenceAsync()
    {
        if (!Connected || _presence != null) return;
        var session = new Services.MarketPresence();
        _presence = session;
        session.Changed += RefreshPresenceLabel;
        session.ConnectionLost += () =>
        {
            if (_presence != session) return;
            ResetPresence();
            RefreshPresenceLabel();
        };
        try { await account.ConnectPresenceAsync(session); }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or TimeoutException or InvalidOperationException or System.Text.Json.JsonException)
        {
            if (_presence == session) ResetPresence();
            RefreshPresenceLabel();
        }
    }

    private void Presence_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = PresenceButton, Placement = PlacementMode.Bottom };
        foreach (var (status,label) in StatusChoices)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = _presence?.Status == status };
            item.Click += async (_, _) => await ChangePresenceAsync(status);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private async Task ChangePresenceAsync(string status)
    {
        if (!Connected || _changingPresence) return;
        _changingPresence = true;
        PresenceButton.IsEnabled = false;
        try
        {
            await ConnectPresenceAsync();
            if (_presence?.Status == null) throw new InvalidOperationException("无法读取 Market 当前状态，请稍后重试。");
            if (_presence.Status != status) await _presence.SetAsync(status);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or TimeoutException or InvalidOperationException)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), ex.Message, "Market 在线状态");
        }
        finally
        {
            PresenceButton.IsEnabled = true;
            _changingPresence = false;
            RefreshPresenceLabel();
        }
    }

    private async void BulkVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (!synchronized || sender is not FrameworkElement button) return;
        bool visible = Equals(button.Tag, "show");
        var orders = _ownRows.Select(r => r.Order).Where(o => o.Visible != visible &&
            o.Type == (_tab == "myBuy" ? "buy" : "sell")).ToArray();
        await RunAsync(() => WriteAsync(async () =>
        {
            foreach (var order in orders) await account.SetVisibleAsync(order.Id, visible);
        }));
    }

    private async void OwnOrder_Click(object sender, RoutedEventArgs e)
    {
        if (!synchronized || sender is not Button { Tag: Row row, CommandParameter: string action }) return;
        var order = row.Order;
        int step = Math.Max(1, order.PerTrade ?? 1);
        switch (action)
        {
            case "edit":
                var editor = new StackPanel { Margin = new Thickness(14) };
                var dialog = new Window { Owner = Window.GetWindow(this), Title = "编辑挂单 · " + row.Name,
                    Content = editor, Width = 340, SizeToContent = SizeToContent.Height,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                    Background = (System.Windows.Media.Brush)FindResource("BgDeep"),
                    Foreground = (System.Windows.Media.Brush)FindResource("TextPrimary") };
                TextBox AddField(string label, int value)
                {
                    editor.Children.Add(new TextBlock { Text = label });
                    var input = new TextBox { Style = (Style)FindResource("DarkInput"), Text = value.ToString(), Margin = new Thickness(0,4,0,8) };
                    editor.Children.Add(input);
                    return input;
                }
                var price = AddField("单价（白金）", order.Platinum);
                var quantity = AddField("数量", order.Quantity);
                var save = new Button { Content = "保存", Style = (Style)FindResource("PrimaryBtn"), IsDefault = true };
                save.Click += (_, _) => dialog.Accept();
                editor.Children.Add(save);
                if (await dialog.ShowSecondary() && synchronized && _ownRows.Contains(row))
                    await RunAsync(async () =>
                    {
                        int newPrice = ReadNumber(price);
                        int newQuantity = ReadNumber(quantity);
                        if (newQuantity % step != 0) throw new ArgumentException($"数量须为 {step} 的倍数。");
                        await WriteAsync(() => account.EditOrderAsync(order.Id, newPrice, newQuantity));
                    });
                break;
            case "increase":
                if (order.Quantity + step <= 9999)
                    await RunAsync(() => WriteAsync(() => account.SetQuantityAsync(order.Id, order.Quantity + step)));
                break;
            case "visibility":
                await RunAsync(() => WriteAsync(() => account.SetVisibleAsync(order.Id, !order.Visible)));
                break;
            case "delete":
            case "close":
                bool delete = action == "delete";
                string prompt = delete ? $"删除「{row.Name}」的挂单？" : $"确认「{row.Name}」已{(order.Type=="sell" ? "售出" : "购买")} ×{step}？";
                if (System.Windows.MessageBox.Show(Window.GetWindow(this), prompt, delete ? "删除挂单" : "确认成交",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                await RunAsync(() => WriteAsync(() => delete ? account.DeleteOrderAsync(order.Id) : account.CloseOrderAsync(order.Id, step)));
                break;
        }
    }
}
