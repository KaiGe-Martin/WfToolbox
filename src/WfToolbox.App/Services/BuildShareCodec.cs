using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

/// <summary>
/// 配装离线分享口令编解码器（WFTB1:...）。
/// 零服务器依赖：将整套配装（含多组配卡、极性、等级、赋能、备注与紫卡）压缩为紧凑 Base64Url 口令，
/// 支持直接在配装库按 Ctrl+V 或点击「导入分享码」无损导入。
/// </summary>
public static partial class BuildShareCodec
{
    public const string Prefix = "WFTB1:";
    private const int MaxEncodedLength = 24 * 1024;
    private const int MaxDecodedBytes = 64 * 1024;
    private const int MaxSheets = 12;

    [GeneratedRegex(@"WFTB1:[A-Za-z0-9\-_]{16,}", RegexOptions.CultureInvariant)]
    private static partial Regex ShareCodeRegex();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = null
    };

    private sealed class SharePayload
    {
        [JsonPropertyName("v")] public int Version { get; set; } = 1;
        [JsonPropertyName("n")] public string? Name { get; set; }
        [JsonPropertyName("o")] public string? Notes { get; set; }
        [JsonPropertyName("r")] public string? Riven { get; set; }
        [JsonPropertyName("s")] public List<ShareSheet>? Sheets { get; set; }
    }

    private sealed class ShareSheet
    {
        [JsonPropertyName("t")] public string? Title { get; set; }
        [JsonPropertyName("l")] public int? Layout { get; set; }
        [JsonPropertyName("c")] public List<ShareSlot>? Slots { get; set; }
    }

    private sealed class ShareSlot
    {
        [JsonPropertyName("p")] public int Pos { get; set; }
        [JsonPropertyName("m")] public string Name { get; set; } = "";
        [JsonPropertyName("k")] public int? Rank { get; set; }
        [JsonPropertyName("s")] public string? Socket { get; set; }
        [JsonPropertyName("a")] public string? CardPolarity { get; set; }
        [JsonPropertyName("v")] public bool? IsRiven { get; set; }
    }

    public static bool ContainsShareCode(string? text) =>
        !string.IsNullOrWhiteSpace(text) && ShareCodeRegex().IsMatch(text);

    public static string? ExtractShareCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = ShareCodeRegex().Match(text);
        return match.Success ? match.Value : null;
    }

    public static string Encode(SavedBuild build)
    {
        var payload = new SharePayload
        {
            Version = 1,
            Name = TrimOrNull(build.Name, 120),
            Notes = TrimOrNull(build.Notes, 1200),
            Riven = TrimOrNull(BuildRivenSpec.NormalizeForStorage(build.Riven), 800),
            Sheets = build.Sheets.Take(MaxSheets).Select(sheet => new ShareSheet
            {
                Title = TrimOrNull(sheet.Title, 80),
                Layout = sheet.Layout is { } layout ? (int)layout : null,
                Slots = (sheet.Slots ?? [])
                    .Where(slot => slot.Position >= 0 && slot.Position < BuildSlot.Labels.Length && !string.IsNullOrWhiteSpace(slot.Name))
                    .Select(slot => new ShareSlot
                    {
                        Pos = slot.Position,
                        Name = slot.Name.Trim(),
                        Rank = slot.Rank,
                        Socket = string.IsNullOrWhiteSpace(slot.Socket) ? null : slot.Socket.Trim(),
                        CardPolarity = string.IsNullOrWhiteSpace(slot.CardPolarity) ? null : slot.CardPolarity.Trim(),
                        IsRiven = slot.IsRivenCard ? true : null
                    }).ToList()
            }).ToList()
        };

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(json, 0, json.Length);
        return Prefix + ToBase64Url(output.ToArray());
    }

    public static bool TryDecode(string? input, out SavedBuild? build, out string error)
    {
        build = null;
        error = "";
        string? code = ExtractShareCode(input);
        if (code == null)
        {
            error = "未检测到有效的配装分享码（需以 WFTB1: 开头）。";
            return false;
        }
        if (code.Length > MaxEncodedLength)
        {
            error = "分享码长度超出限制，请检查是否粘贴了多余内容。";
            return false;
        }

        try
        {
            byte[] compressed = FromBase64Url(code[Prefix.Length..]);
            using var inputMs = new MemoryStream(compressed);
            using var deflate = new DeflateStream(inputMs, CompressionMode.Decompress);
            using var decodedMs = new MemoryStream();
            byte[] buffer = new byte[4096];
            int total = 0;
            int read;
            while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxDecodedBytes)
                {
                    error = "分享码内容异常过大，已拒绝导入。";
                    return false;
                }
                decodedMs.Write(buffer, 0, read);
            }

            var payload = JsonSerializer.Deserialize<SharePayload>(decodedMs.ToArray(), JsonOptions);
            if (payload == null || payload.Version != 1 || payload.Sheets == null || payload.Sheets.Count == 0)
            {
                error = "分享码版本不受支持或数据不完整。";
                return false;
            }

            var sheets = new List<BuildSheet>();
            foreach (var rawSheet in payload.Sheets.Take(MaxSheets))
            {
                BuildLayoutKind? layout = rawSheet.Layout is int lv && Enum.IsDefined(typeof(BuildLayoutKind), lv)
                    ? (BuildLayoutKind)lv
                    : null;

                var slots = BuildSlot.Empty();
                if (rawSheet.Slots != null)
                {
                    foreach (var s in rawSheet.Slots)
                    {
                        if (s.Pos < 0 || s.Pos >= BuildSlot.Labels.Length || string.IsNullOrWhiteSpace(s.Name)) continue;
                        string name = s.Name.Trim();
                        bool isRiven = s.IsRiven == true;
                        var mod = isRiven ? null : BuildModCatalog.Find(name);
                        slots[s.Pos] = slots[s.Pos] with
                        {
                            Name = mod?.Name ?? name,
                            Rank = s.Rank is >= 0 and <= 10 ? s.Rank : null,
                            Socket = s.Socket ?? "",
                            CardPolarity = s.CardPolarity ?? "",
                            IsRiven = isRiven,
                            Review = false
                        };
                    }
                }

                layout ??= BuildLayoutReader.InferLayout(rawSheet.Title ?? payload.Name ?? "", slots);
                sheets.Add(new BuildSheet(
                    Guid.NewGuid(),
                    rawSheet.Title ?? "",
                    layout,
                    slots,
                    HasReadCardDetails: true,
                    NeedsLayout: false));
            }

            var first = sheets[0];
            build = new SavedBuild(
                first.Id,
                DateTimeOffset.Now,
                payload.Name ?? "",
                payload.Notes ?? "",
                payload.Riven ?? "")
            {
                SheetTitle = first.Title,
                Layout = first.Layout,
                Slots = first.Slots,
                HasReadCardDetails = first.HasReadCardDetails,
                NeedsLayout = false,
                AdditionalSheets = sheets.Count > 1 ? sheets.Skip(1).ToArray() : null
            };
            return true;
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or JsonException or ArgumentException)
        {
            error = "分享码已损坏或不完整，请重新复制整段口令。";
            return false;
        }
    }

    public static string FormatSummary(SavedBuild build)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"【WfToolbox 配装分享】{build.DisplayName}");
        int idx = 1;
        foreach (var sheet in build.Sheets)
        {
            var layout = BuildLayout.Find(sheet.Layout);
            string head = $"▸ 配卡 {idx++}";
            if (layout != null) head += $"（{layout.Title}）";
            if (!string.IsNullOrWhiteSpace(sheet.Title)) head += $" · {sheet.Title.Trim()}";
            sb.AppendLine(head);

            var slots = BuildSlot.Complete(sheet.Slots);
            var mains = (layout != null
                    ? layout.MainSlots.Select(s => slots[s.Position])
                    : slots.Take(8))
                .Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .Select(s => s.Rank is int r ? $"{s.Name}(R{r})" : s.Name)
                .ToList();
            if (mains.Count > 0)
                sb.AppendLine("  MOD：" + string.Join(" / ", mains));

            var extras = (layout != null
                    ? layout.Extras.Select(s => (s.Label, Slot: slots[s.Position]))
                    : slots.Skip(8).Take(4).Select(s => (s.Label, Slot: s)))
                .Where(x => !string.IsNullOrWhiteSpace(x.Slot.Name))
                .Select(x => $"{x.Label}:{x.Slot.Name}")
                .ToList();
            if (layout != null && !string.IsNullOrWhiteSpace(slots[11].Name) && layout.Extras.All(e => e.Position != 11))
                extras.Add($"赋能 2:{slots[11].Name}");
            if (extras.Count > 0)
                sb.AppendLine("  槽位：" + string.Join(" · ", extras));
        }

        if (!string.IsNullOrWhiteSpace(build.Notes))
            sb.AppendLine("备注：" + build.Notes.Trim().Replace("\r\n", " ").Replace("\n", " "));
        if (!string.IsNullOrWhiteSpace(build.Riven))
            sb.AppendLine("紫卡：" + BuildRivenSpec.NormalizeForStorage(build.Riven).Replace("\r\n", " ").Replace("\n", " "));
        sb.AppendLine("口令（复制后在 WfToolbox 配装库 Ctrl+V 一键导入）：");
        sb.Append(Encode(build));
        return sb.ToString();
    }

    private static string? TrimOrNull(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string trimmed = value.Trim();
        return trimmed.Length > maxLen ? trimmed[..maxLen] : trimmed;
    }

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        string s = text.Replace('-', '+').Replace('_', '/');
        int mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        else if (mod == 1) throw new FormatException("Base64Url 长度无效。");
        return Convert.FromBase64String(s);
    }
}
