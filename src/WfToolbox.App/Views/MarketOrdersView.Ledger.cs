using System.IO;
using System.Windows;
using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MarketOrdersView
{
    private int _ledgerDays = 1;
    private string? _failedLedgerAccount;

    private async Task<bool> CloseAndRecordAsync(PersonalOrder order, int quantity,
        Func<bool>? stillCurrent = null, IReadOnlyList<PersonalOrder>? expected = null)
    {
        string owner = AccountName;
        string name = _ownRows.FirstOrDefault(r => r.Order.Id == order.Id)?.Name ?? order.ItemId;
        if (stillCurrent == null)
            await account.CloseOrderAsync(order.Id, quantity);
        else if (!await account.CloseMatchedOrderAsync(order, quantity, stillCurrent, expected))
            return false;

        // WFM 已确认成交，本地写入失败不能触发重发。
        try
        {
            if (string.IsNullOrWhiteSpace(owner)) throw new InvalidDataException();
            new TradeLedger(AppPaths.ConfigDir, owner).Append(TradeReceipt.FromOrder(order, name, quantity, DateTime.UtcNow));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _failedLedgerAccount = owner;
        }
        return true;
    }

    private void LedgerPeriod_Click(object sender, RoutedEventArgs e)
    {
        _ledgerDays = int.Parse((string)((FrameworkElement)sender).Tag);
        RenderLedger();
    }

    private void RenderLedger()
    {
        foreach (FrameworkElement button in LedgerFilters.Children)
            button.Style = (Style)FindResource((string)button.Tag == _ledgerDays.ToString() ? "SegPillActiveBtn" : "SegPillBtn");
        bool available = Connected && !string.IsNullOrWhiteSpace(AccountName);
        var rows = new List<TradeReceipt>();
        bool incomplete = false;
        if (available)
        {
            try { rows = new TradeLedger(AppPaths.ConfigDir, AccountName).Read(_ledgerDays, DateTime.Today, out incomplete); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { incomplete = true; }
        }
        var income = rows.Where(r => r.Amount > 0).Sum(r => r.Amount);
        var expense = -rows.Where(r => r.Amount < 0).Sum(r => r.Amount);
        LedgerIncome.Text = $"{income:N0}";
        LedgerExpense.Text = $"{expense:N0}";
        LedgerBalance.Text = $"{income - expense:+#,0;-#,0;0}";
        LedgerRows.ItemsSource = rows;
        LedgerNote.Text = !available ? "登录 WFM 后查看当前账号在本机的收支记录。" :
            incomplete || _failedLedgerAccount == AccountName ? "部分记录读写失败，合计可能不完整。请勿重复登记成交。" :
            (rows.Count == 0 ? "暂无成交" : $"共 {rows.Count} 笔") + "  ·  仅统计本机通过工具确认的 WFM 成交，按本地日期计算。";
    }
}
