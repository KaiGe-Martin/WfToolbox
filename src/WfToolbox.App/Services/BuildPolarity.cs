namespace WfToolbox.App.Services;

public sealed record BuildPolarity(string Value, string Title, string? Asset = null, string Mark = "")
{
    public string? Icon => Asset == null ? null : $"pack://application:,,,/WfToolbox;component/Assets/Polarities/{Asset}.png";
    private static readonly BuildPolarity[] Symbols = [
        new("V","Madurai","Madurai"), new("—","Naramon","Naramon"), new("D","Vazarin","Vazarin"),
        new("Zenurik","Zenurik","Zenurik"), new("Unairu","Unairu","Unairu"), new("Penjaga","Penjaga","Penjaga"),
        new("Umbra","Umbra","Umbra"), new("通用","通用","Any") ];
    public static readonly BuildPolarity[] CardChoices = [new("","未知",Mark:"?"), .. Symbols, new("无","无极性",Mark:"○")];
    public static readonly BuildPolarity[] SocketChoices = [new("","未知",Mark:"?"), new("无","未极化",Mark:"○"),
        new("匹配","极性匹配",Mark:"✓"), new("不匹配","极性不匹配",Mark:"≠"), .. Symbols];
    public static BuildPolarity Resolve(string value, bool socket) =>
        value == "未知" ? CardChoices[0] : value == "任意" ? new(value,"任意","Any") :
        (socket ? SocketChoices : CardChoices).FirstOrDefault(p => p.Value == value) ?? new(value,value,Mark:"?");
}
