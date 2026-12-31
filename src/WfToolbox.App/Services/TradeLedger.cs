using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WfToolbox.App.Services;

internal record TradeReceipt(DateTime Utc, string Item, int Quantity, long Amount)
{
    [JsonIgnore] public string TimeLabel => Utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    [JsonIgnore] public string Direction => Amount > 0 ? "售出" : "买入";
    [JsonIgnore] public string AmountLabel => Amount.ToString("+#,0;-#,0;0");

    public static TradeReceipt FromOrder(PersonalOrder order, string name, int quantity, DateTime utc)
    {
        int size = order.PerTrade ?? 1;
        if (size < 1 || quantity < 1 || quantity > order.Quantity || quantity % size != 0 ||
            order.Type is not ("sell" or "buy") || order.Platinum <= 0)
            throw new InvalidDataException("成交规格不完整");
        long amount = (long)order.Platinum * (quantity / size);
        return new(utc, name, quantity, order.Type == "sell" ? amount : -amount);
    }
}

internal sealed class TradeLedger(string directory, string account)
{
    private readonly string _path = Path.Combine(directory, "trade-history-" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account.Trim().ToUpperInvariant()))) + ".jsonl");

    public void Append(TradeReceipt receipt)
    {
        Directory.CreateDirectory(directory);
        File.AppendAllText(_path, JsonSerializer.Serialize(receipt) + Environment.NewLine);
    }

    public List<TradeReceipt> Read(int days, DateTime today, out bool incomplete)
    {
        incomplete = false;
        var rows = new List<TradeReceipt>();
        if (!File.Exists(_path)) return rows;
        var start = days == 0 ? DateTime.MinValue : today.Date.AddDays(1 - days);
        foreach (var line in File.ReadLines(_path))
        {
            try
            {
                var row = JsonSerializer.Deserialize<TradeReceipt>(line);
                if (row == null || row.Utc == default || row.Amount == 0 || row.Quantity < 1 || string.IsNullOrWhiteSpace(row.Item))
                    incomplete = true;
                else
                {
                    var date = row.Utc.ToLocalTime().Date;
                    if (date >= start && date <= today.Date) rows.Add(row);
                }
            }
            catch (JsonException) { incomplete = true; }
        }
        return rows.OrderByDescending(r => r.Utc).ToList();
    }
}
