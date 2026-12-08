using System.Text.Json;

namespace WfToolbox.App.Services;

public sealed record ResurgenceOffer(string Projection, int? Aya);

public sealed record ResurgenceRotation(DateTime ExpiryUtc, IReadOnlyList<ResurgenceOffer> Offers)
{
    public static ResurgenceRotation? Read(JsonElement root, DateTime now)
    {
        if (!root.TryGetProperty("PrimeVaultTraders", out var traders) || traders.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var trader in traders.EnumerateArray())
        {
            if (Timestamp(trader, "Activation") is not DateTime start || start > now ||
                Timestamp(trader, "Expiry") is not DateTime end || end <= now ||
                !trader.TryGetProperty("Manifest", out var manifest) || manifest.ValueKind != JsonValueKind.Array)
                continue;

            var offers = new List<ResurgenceOffer>();
            foreach (var row in manifest.EnumerateArray())
            {
                if (!row.TryGetProperty("ItemType", out var item) || item.GetString() is not string path ||
                    !path.Contains("/Game/Projections/", StringComparison.Ordinal)) continue;
                int? aya = row.TryGetProperty("RegularPrice", out var price) && price.TryGetInt32(out var cost) ? cost : null;
                offers.Add(new(path.Split('/')[^1], aya));
            }
            return new(end, offers.DistinctBy(o => o.Projection).ToList());
        }
        return null;
    }

    private static DateTime? Timestamp(JsonElement parent, string key)
    {
        if (!parent.TryGetProperty(key, out var obj) || !obj.TryGetProperty("$date", out var date) ||
            !date.TryGetProperty("$numberLong", out var value) || !long.TryParse(value.ToString(), out var ms)) return null;
        return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    }
}
