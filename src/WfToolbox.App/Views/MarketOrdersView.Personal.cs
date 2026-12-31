using System.IO;
using System.Net.WebSockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Button = System.Windows.Controls.Button;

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
        string name = Services.StreamerModeState.IsEnabled ? "WFM" : AccountName;
        PresenceLabel.Text = $"{name} · {label} ▾";
        PresenceButton.ToolTip = Services.StreamerModeState.IsEnabled ? $"Warframe Market · {label}" : $"{AccountName} · {label}";
    }

    public void RefreshPrivacyDisplay()
    {
        RefreshPresenceLabel();
        DisplayOffers(_quote);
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
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = PresenceButton, Placement = PlacementMode.Bottom,
            Style = (Style)FindResource("PresenceMenu"), ItemContainerStyle = (Style)FindResource("TaskWatchItem") };
        foreach (var (status,label) in StatusChoices)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = _presence?.Status == status };
            item.Click += async (_, _) => await ChangePresenceAsync(status);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal async Task<string?> ReadPresenceAsync()
    {
        await ConnectPresenceAsync();
        return _presence?.Status;
    }

    internal async Task<bool> ChangePresenceAsync(string status)
    {
        if (!Connected || _changingPresence) return false;
        _changingPresence = true;
        PresenceButton.IsEnabled = false;
        try
        {
            await ConnectPresenceAsync();
            if (_presence?.Status == null) throw new InvalidOperationException("无法读取 Market 当前状态，请稍后重试。");
            var session = _presence;
            if (session.Status != status) await session.SetAsync(status);
            return _presence == session && session.Status == status;
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or TimeoutException or InvalidOperationException)
        {
            AppDialog.Show(Window.GetWindow(this), ex.Message, "Market 在线状态");
            return false;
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
                var item = bySlug.Values.FirstOrDefault(i => i.Id == order.ItemId);
                var dialog = new EditOrderWindow(order, item, row.Name, row.Visual, AccountName, _market)
                    { Owner = Window.GetWindow(this) };
                if (await dialog.ShowSecondary() && synchronized && _ownRows.Contains(row))
                    await RunAsync(() => WriteAsync(() => account.EditOrderAsync(order.Id,
                        dialog.OrderPrice, dialog.TotalQuantity, dialog.PerTrade)));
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
                if (AppDialog.Show(Window.GetWindow(this), prompt, delete ? "删除挂单" : "确认成交",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (!synchronized || !_ownRows.Contains(row)) return;
                await RunAsync(() => WriteAsync(() => delete ? account.DeleteOrderAsync(order.Id) : CloseAndRecordAsync(order, step)));
                break;
        }
    }
}
