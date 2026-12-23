namespace WfToolbox.App.Services;

// Community builds: https://forums.warframe.com/topic/1448294-best-progenitors-for-every-coda-kuva-tenet-weapon-v311/
// Frame examples: https://progametalk.com/warframe/progenitor-guide/
internal record WeaponElement(string Element, string Build, string? Shop = null)
{
    internal string Source => Shop != null ? $"{Shop} · 兑换前查看当期轮换属性" :
        "源生战甲示例   " + (Element switch
        {
            "磁力" => "Mag、Mesa、Harrow、Xaku",
            "毒素" => "Saryn、Nekros、Khora、Ivara",
            "电击" => "Volt、Excalibur、Gyre、Nova",
            "冰冻" => "Frost、Revenant、Gara、Hildryn",
            "火焰" => "Ember、Wisp、Nezha、Protea",
            _ => ""
        });

    internal string ColorKey => Element switch
    {
        "磁力" => "AccentPurple", "毒素" => "AccentGreen", "电击" => "AccentGold",
        "冰冻" => "AccentCyan", "火焰" => "AccentRed", _ => "TextSecondary"
    };

    private const string Glast = "中继站 · Ergo Glast";
    private const string Eleanor = "霍瓦尼亚商场 · Eleanor";

    internal static WeaponElement? For(string name) => name switch
    {
        "Kuva Bramma" or "Kuva Tonkor" or "Kuva Zarr" or "Kuva Chakkhurr" or "Kuva Kraken"
            => new("毒素", "加一张冰冻卡即可配病毒，留出槽位强化暴击或多重射击"),
        "Kuva Hek" => new("冰冻", "配合毒素卡组成病毒，适合次要射击爆发"),
        "Kuva Ghoulsaw" or "Kuva Shildeg" => new("电击", "保留独立电击触发，搭配近战·侵染"),
        "Kuva Nukor" => new("磁力", "配合自带辐射，多挂一种异常，适合异常增伤配装"),
        "Kuva Sobek" => new("磁力", "酸性弹药通用配法，偏重持续灼烧可选火焰"),
        "Kuva Ogris" => new("磁力", "兼顾护盾与超宏防护，保留元素组合空间"),
        "Kuva Karak" or "Kuva Twin Stubbas" or "Kuva Quartakk" or "Kuva Kohm" or "Kuva Brakk"
            or "Kuva Ayanga" or "Kuva Grattler" or "Kuva Hind" or "Kuva Seer" or "Kuva Drakgoon"
            => new("磁力", "额外克制护盾与超宏防护，不影响其他元素组合"),

        "Tenet Envoy" => new("毒素", "与自带冰冻组合成病毒"),
        "Tenet Arca Plasmor" => new("电击", "可配腐蚀，偏重多种异常时可选磁力"),
        "Tenet Cycron" => new("火焰", "提高火焰伤害占比，适合叠加灼烧"),
        "Tenet Tetra" => new("电击", "适合电击范围触发，兼顾破盾可选磁力"),
        "Tenet Glaxion" => new("磁力", "保留自带冰冻的配装空间，想直接合成爆炸可选火焰"),
        "Tenet Detron" or "Tenet Spirex" or "Tenet Plinx" or "Tenet Diplos"
            or "Tenet Flux Rifle" or "Tenet Quanta"
            => new("磁力", "额外增加异常种类，不占用其他元素组合"),
        "Tenet Ferrox" => new("电击", "强化投掷后的电场，想合成腐蚀可选毒素", Glast),
        "Tenet Exec" or "Tenet Grigori" or "Tenet Livia" or "Tenet Agendus"
            => new("电击", "搭配近战·侵染时，保留独立电击触发", Glast),

        "Coda Bassocyst" => new("电击", "适合范围电击，偏重灼烧可选火焰", Eleanor),
        "Coda Caustacyst" or "Coda Hirudo" or "Coda Motovore" or "Coda Pathocyst"
            => new("电击", "搭配近战·侵染时，保留独立电击触发", Eleanor),
        "Coda Mire" => new("磁力", "保留毒素伤害，兼顾超宏防护", Eleanor),
        "Coda Tysis" or "Coda Sporothrix" or "Dual Coda Torxica" or "Coda Catabolyst"
            or "Coda Bubonico" or "Coda Synapse" or "Coda Pox" or "Coda Hema"
            => new("磁力", "适合多异常配装，保留自带元素的组合空间", Eleanor),
        _ => null
    };
}
