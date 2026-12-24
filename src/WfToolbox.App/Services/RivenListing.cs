namespace WfToolbox.App.Services;

internal sealed record RivenListing(string Weapon, string Name, int Mastery, int Rank, int Rolls, string Polarity,
    List<(double Val, RivenAttrEntry Attr, bool IsCurse)> Stats, int Start, int? Buyout, string Note)
{
    internal static IEnumerable<string> Names(RivenAttrEntry[] buffs)
    {
        if (buffs.Length is not (2 or 3)) yield break;
        foreach (var first in buffs)
        foreach (var last in buffs.Reverse().Where(a => a != first))
        {
            var middle = buffs.FirstOrDefault(a => a != first && a != last);
            if (first.Prefix.Length == 0 || last.Suffix.Length == 0 || middle?.Prefix.Length == 0) continue;
            yield return first.Prefix + (middle == null ? "" : "-" + middle.Prefix.ToLowerInvariant()) + last.Suffix.ToLowerInvariant();
        }
    }

    internal object Payload() => new
    {
        starting_price = Start, buyout_price = Buyout, minimal_increment = 1, minimal_reputation = 0,
        @private = false, note = Note,
        item = new
        {
            type = "riven", weapon_url_name = Weapon, name = Name.ToLowerInvariant(),
            mastery_level = Mastery, mod_rank = Rank, re_rolls = Rolls, polarity = Polarity,
            attributes = Stats.Select(s => new
            {
                url_name = s.Attr.Slug, positive = !s.IsCurse,
                value = s.Attr.Unit == "multiply" ? Math.Round(1 + s.Val / 100, 4) : s.Val
            })
        }
    };
}
