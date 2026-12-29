using System.IO;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class TradeLedgerTests
{
    [Fact]
    public void LedgerScopesByAccountAndCountsLocalCalendarDaysAndBatches()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var ledger = new TradeLedger(dir, "Tenno");
            var today = new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Local);
            var order = new PersonalOrder("test", "part", "sell", 15, 6, true, null, null, null, null, null, 3);
            foreach (int age in new[] { 0, 6, 7, 29, 30 })
                ledger.Append(TradeReceipt.FromOrder(order, "部件", 6, today.AddDays(-age).ToUniversalTime()));
            ledger.Append(TradeReceipt.FromOrder(order with { Type = "buy" }, "部件", 3, today.ToUniversalTime()));
            Assert.Throws<InvalidDataException>(() => TradeReceipt.FromOrder(order, "部件", 5, today));
            Assert.Equal(15, ledger.Read(1, today, out _).Sum(r => r.Amount));
            Assert.Equal(3, ledger.Read(7, today, out _).Count);
            Assert.Equal(5, ledger.Read(30, today, out _).Count);
            Assert.Equal(6, new TradeLedger(dir, "TENNO").Read(0, today, out bool incomplete).Count);
            Assert.False(incomplete);
            Assert.Empty(new TradeLedger(dir, "Other").Read(0, today, out _));
        }
        finally { Directory.Delete(dir, true); }
    }
}
