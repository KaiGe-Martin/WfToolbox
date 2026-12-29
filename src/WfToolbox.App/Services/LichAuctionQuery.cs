using System.Text.Json;

namespace WfToolbox.App.Services;

internal sealed record LichOffer(string Attributes, string Quirk, string Status, int Start, int? Price, bool Direct)
{
    public string Activity => Status == "ingame" ? "游戏中" : Status == "online" ? "在线" : "离线";
    public string Quote => Direct ? $"直售 {Price}p" : Price.HasValue ? $"买断 {Price}p" : "无买断价";
    public string Details => Direct ? Quirk : $"起拍 {Start}p　·　{Quirk}";
}

internal sealed record LichAuctionQuery(LichCategory Category, string Weapon, string? Element, int Min, int Max, bool? Ephemera)
{
    internal static (int Min, int Max) DamageRange(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (25, 60);
        var parts = input.Split('-', '–', '~', '～', '至');
        if (parts.Length <= 2 && int.TryParse(parts[0].Trim().TrimEnd('%', '％'), out int min)
            && int.TryParse(parts[^1].Trim().TrimEnd('%', '％'), out int max)
            && min >= 25 && min <= max && max <= 60) return (min, max);
        throw new ArgumentException("伤害请填 25–60 的整数或区间，例如 45 或 40-50。留空表示不限。");
    }

    internal string Url()
    {
        if (!Category.Weapons.ContainsKey(Weapon)) throw new ArgumentException("请先选择武器。");
        var url = $"https://api.warframe.market/v1/auctions/search?type={Category.Type}&weapon_url_name={Weapon}&sort_by=price_asc";
        if (Element != null) url += $"&element={Element}";
        if (Min > 25) url += $"&damage_min={Min}";
        if (Max < 60) url += $"&damage_max={Max}";
        if (Ephemera.HasValue) url += Ephemera.Value ? "&having_ephemera=true" : "&having_ephemera=false";
        return url;
    }

    internal (LichOffer[] Offers, int Returned) Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var auctions = Field(Field(doc.RootElement, "payload"), "auctions");
        if (auctions.ValueKind != JsonValueKind.Array) throw new JsonException();
        var offers = new List<LichOffer>();
        foreach (var row in auctions.EnumerateArray())
        {
            var item = Field(row, "item");
            if (Flag(row, "visible") != true || Flag(row, "closed") != false || Flag(row, "private") != false ||
                Text(item, "type") != Category.Type || Text(item, "weapon_url_name") != Weapon ||
                Text(item, "element") is not string element || !LichCategory.Elements.TryGetValue(element, out var name) ||
                (Element != null && element != Element) || Number(item, "damage") is not int damage || damage < Min || damage > Max ||
                Flag(item, "having_ephemera") is not bool has || (Ephemera.HasValue && Ephemera != has)) continue;

            var status = Text(Field(row, "owner"), "status");
            if (status is not ("ingame" or "online" or "offline") || Flag(row, "is_direct_sell") is not bool direct ||
                Number(row, "starting_price") is not int start || start <= 0) continue;
            var price = direct ? start : Number(row, "buyout_price");
            if (price < start) continue;
            var quirk = Text(item, "quirk") ?? "none";
            offers.Add(new($"{name} {damage}%　·　{(has ? "有幻纹" : "无幻纹")}",
                quirk == "none" ? "无怪癖" : Category.Quirks.GetValueOrDefault(quirk, quirk), status, start, price, direct));
        }
        return (offers.OrderBy(x => x.Price ?? int.MaxValue).ThenBy(x => x.Start).ToArray(), auctions.GetArrayLength());
    }

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Number(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int n) ? n : null;

    private static bool? Flag(JsonElement obj, string key) => Field(obj, key).ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.False => false, _ => null
    };
}
