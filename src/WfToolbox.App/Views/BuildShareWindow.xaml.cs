using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Clipboard = System.Windows.Clipboard;

namespace WfToolbox.App.Views;

public partial class BuildShareWindow : Window
{
    private readonly bool _importMode;
    private readonly SavedBuild? _exportBuild;
    private readonly string _encodedCode = "";

    public SavedBuild? ImportedBuild { get; private set; }

    public BuildShareWindow(SavedBuild? buildToExport = null, string? initialImportText = null)
    {
        InitializeComponent();
        AppDialog.StyleWindow(this);
        _exportBuild = buildToExport;
        _importMode = buildToExport == null;

        if (!_importMode && buildToExport != null)
        {
            Title = "分享配装";
            HeaderTitle.Text = buildToExport.DisplayName;
            HeaderSubtitle.Text = "离线无损口令 · 零服务器依赖。对方复制后在配装库直接按 Ctrl+V 或点「导入分享码」即可完整还原。";
            ModeBadgeText.Text = "离线口令 WFTB1";
            InputLabel.Text = "配装分享码（发给好友或贴到评论区）";
            ExportActions.Visibility = Visibility.Visible;
            ImportActions.Visibility = Visibility.Collapsed;

            _encodedCode = BuildShareCodec.Encode(buildToExport);
            CodeBox.IsReadOnly = true;
            CodeBox.Text = _encodedCode;
            CharCountText.Text = $"{_encodedCode.Length} 字符";
            RenderBuildPreview(buildToExport, isPreviewForImport: false);
        }
        else
        {
            Title = "导入配装分享码";
            HeaderTitle.Text = "导入好友分享的配装";
            HeaderSubtitle.Text = "粘贴以 WFTB1: 开头的分享码，或者直接粘贴整段带口令的聊天记录，系统会自动提取并预览卡槽。";
            ModeBadgeText.Text = "无损导入";
            InputLabel.Text = "粘贴分享码或整段分享消息";
            ExportActions.Visibility = Visibility.Collapsed;
            ImportActions.Visibility = Visibility.Visible;

            CodeBox.IsReadOnly = false;
            if (!string.IsNullOrWhiteSpace(initialImportText))
                CodeBox.Text = initialImportText.Trim();
            else
                TryPrefillClipboard();
            UpdateImportPreview();
            Loaded += (_, _) => CodeBox.Focus();
        }
    }

    private void TryPrefillClipboard()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText();
                if (BuildShareCodec.ContainsShareCode(text))
                    CodeBox.Text = text.Trim();
            }
        }
        catch { }
    }

    private void RenderBuildPreview(SavedBuild build, bool isPreviewForImport)
    {
        var sheets = build.Sheets.ToList();
        int totalCards = sheets.Sum(s => (s.Slots ?? []).Count(slot => !string.IsNullOrWhiteSpace(slot.Name)));
        PreviewCard.BorderBrush = (Brush)FindResource(isPreviewForImport ? "AccentGreen" : "BorderSubtle");
        PreviewTitle.Text = build.DisplayName;
        PreviewMeta.Text = $"{sheets.Count} 组配卡 · {totalCards} 张卡片/赋能";

        var lines = new List<string>();
        int idx = 1;
        foreach (var sheet in sheets.Take(3))
        {
            var layout = BuildLayout.Find(sheet.Layout);
            var names = (sheet.Slots ?? [])
                .Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .Select(s => s.Name)
                .ToList();
            string label = $"配卡 {idx++}" + (layout != null ? $"（{layout.Title}）" : "");
            if (!string.IsNullOrWhiteSpace(sheet.Title)) label += $" · {sheet.Title}";
            lines.Add(names.Count > 0 ? $"{label}：{string.Join(" / ", names)}" : $"{label}：（空配卡）");
        }
        if (sheets.Count > 3) lines.Add($"… 另外还有 {sheets.Count - 3} 组配卡");
        if (!string.IsNullOrWhiteSpace(build.Riven))
            lines.Add("紫卡：" + BuildRivenSpec.NormalizeForStorage(build.Riven).Replace("\r\n", " ").Replace("\n", " "));
        if (!string.IsNullOrWhiteSpace(build.Notes)) lines.Add("含配装备注说明");

        PreviewBody.Foreground = (Brush)FindResource("TextSecondary");
        PreviewBody.Text = string.Join("\n", lines);
    }

    private void UpdateImportPreview()
    {
        string raw = CodeBox.Text;
        CharCountText.Text = raw.Length > 0 ? $"{raw.Length} 字符" : "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            ImportedBuild = null;
            ImportConfirmBtn.IsEnabled = false;
            PreviewCard.BorderBrush = (Brush)FindResource("BorderSubtle");
            PreviewTitle.Text = "等待粘贴分享码";
            PreviewMeta.Text = "";
            PreviewBody.Foreground = (Brush)FindResource("TextSecondary");
            PreviewBody.Text = "提示：在配装库主页面直接按 Ctrl+V 也可以免弹窗一键导入分享码。";
            return;
        }

        if (BuildShareCodec.TryDecode(raw, out var parsed, out var error) && parsed != null)
        {
            ImportedBuild = parsed;
            ImportConfirmBtn.IsEnabled = true;
            RenderBuildPreview(parsed, isPreviewForImport: true);
            HideFeedback();
        }
        else
        {
            ImportedBuild = null;
            ImportConfirmBtn.IsEnabled = false;
            PreviewCard.BorderBrush = (Brush)FindResource("AccentRed");
            PreviewTitle.Text = "未能识别分享码";
            PreviewMeta.Text = "";
            PreviewBody.Foreground = (Brush)FindResource("AccentRed");
            PreviewBody.Text = error;
        }
    }

    private void CodeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_importMode) UpdateImportPreview();
    }

    private async void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_encodedCode)) return;
        CopyCodeBtn.IsEnabled = false;
        try
        {
            if (await WhisperClipboard.CopyAsync(_encodedCode))
                ShowFeedback("✓ 已复制配装分享码，直接粘贴发给好友即可。", isError: false);
            else
            {
                CodeBox.Focus();
                CodeBox.SelectAll();
                ShowFeedback("剪贴板正被其他软件占用，已为你全选分享码，可直接按 Ctrl+C 复制。", isError: true);
            }
        }
        finally { CopyCodeBtn.IsEnabled = true; }
    }

    private async void CopySummary_Click(object sender, RoutedEventArgs e)
    {
        if (_exportBuild == null) return;
        CopySummaryBtn.IsEnabled = false;
        try
        {
            if (await WhisperClipboard.CopyAsync(BuildShareCodec.FormatSummary(_exportBuild)))
                ShowFeedback("✓ 已复制完整配装文字摘要与分享码，适合直接发群或贴到评论区。", isError: false);
            else
                ShowFeedback($"{WhisperClipboard.Busy}，请稍后再点一次。", isError: true);
        }
        finally { CopySummaryBtn.IsEnabled = true; }
    }

    private async void PasteClipboard_Click(object sender, RoutedEventArgs e)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (System.Windows.Forms.Clipboard.ContainsText())
                {
                    CodeBox.Text = System.Windows.Forms.Clipboard.GetText().Trim();
                    return;
                }
                ShowFeedback("剪贴板里没有文本内容。", isError: true);
                return;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                if (attempt < 3) await Task.Delay(60 * (attempt + 1));
            }
        }
        ShowFeedback($"{WhisperClipboard.Busy}，请直接点击上方输入框按 Ctrl+V 粘贴。", isError: true);
    }

    private void ImportConfirm_Click(object sender, RoutedEventArgs e)
    {
        if (ImportedBuild == null) return;
        this.Accept();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowFeedback(string message, bool isError)
    {
        FeedbackText.Text = message;
        FeedbackText.Foreground = (Brush)FindResource(isError ? "AccentRed" : "AccentGreen");
        FeedbackText.Visibility = Visibility.Visible;
    }

    private void HideFeedback() => FeedbackText.Visibility = Visibility.Collapsed;
}
