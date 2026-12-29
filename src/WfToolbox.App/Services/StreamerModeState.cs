namespace WfToolbox.App.Services;

/// <summary>
/// 直播模式（隐私保护）运行时状态与脱敏辅助。
/// 开启后隐藏个人头像、游戏昵称、WFM 账号名及 24 位 GID，关闭后即时恢复，不影响后台正常同步与交易逻辑。
/// </summary>
public static class StreamerModeState
{
    public static bool IsEnabled { get; private set; }

    public static event Action<bool>? Changed;

    public static void Apply(bool enabled)
    {
        if (IsEnabled == enabled) return;
        IsEnabled = enabled;
        Changed?.Invoke(enabled);
    }

    public static bool IsSelfName(string? candidate, params string?[] selfNames)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        string trimmed = candidate.Trim();
        foreach (var own in selfNames)
        {
            if (string.IsNullOrWhiteSpace(own)) continue;
            if (string.Equals(trimmed, own.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static string MaskSellerName(string? sellerName, params string?[] selfNames)
    {
        if (string.IsNullOrWhiteSpace(sellerName)) return "";
        if (!IsEnabled) return sellerName;
        return IsSelfName(sellerName, selfNames) ? "★ 我" : sellerName;
    }

    public static string MaskSyncMessage(string message, string? displayName, string? gid)
    {
        if (!IsEnabled || string.IsNullOrEmpty(message)) return message;
        string masked = message;
        if (!string.IsNullOrWhiteSpace(displayName))
            masked = masked.Replace(displayName, "Tenno（已隐藏）", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(gid))
            masked = masked.Replace(gid, "************************", StringComparison.OrdinalIgnoreCase);
        return masked;
    }
}
