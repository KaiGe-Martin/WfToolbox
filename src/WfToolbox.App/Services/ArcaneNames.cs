namespace WfToolbox.App.Services;

// 客户端与 WFM 简中曾使用不同的名称，保留旧名供搜索、OCR 和百科查找。
internal static class ArcaneNames
{
    internal static (string Current, string Former)? Resolve(string english) => english switch
    {
        "Primary Debilitate" => ("主要·衰变", "主要·衰弱"),
        "Shotgun Chipflip" => ("霰弹·逆转", "霰弹枪逆转"),
        "Arcane Transposition" => ("赋能·转化", "赋能·移位"),
        "Arcane Excision" => ("赋能·切除", "赋能·剔除"),
        _ => null
    };
}
