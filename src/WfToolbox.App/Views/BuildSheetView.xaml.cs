namespace WfToolbox.App.Views;

public partial class BuildSheetView : System.Windows.Controls.UserControl
{
    internal Guid SheetId { get; }

    internal System.Windows.Media.Imaging.BitmapSource? Candidate { get; set; }
    internal bool Changing { get; set; }
    internal bool ChooseLayout { get; set; }
    private int _messageVersion;
    private string? _error;

    internal void RefreshPaste(bool targeted, bool reading)
    {
        if (reading) { _messageVersion++; _error = null; }
        Paste.Content = reading ? "正在识别配卡…" : _error ??
            (targeted ? "粘贴截图到此组    Ctrl+V" : "粘贴截图到此组");
        Paste.SetResourceReference(ForegroundProperty, _error == null ? "AccentCyan" : "AccentRed");
        Paste.IsEnabled = !reading;
    }

    internal async Task ShowFailureAsync(string message, Func<bool> targeted)
    {
        int version = ++_messageVersion;
        _error = message;
        RefreshPaste(targeted(), false);
        await Task.Delay(3000);
        if (version != _messageVersion) return;
        _error = null;
        RefreshPaste(targeted(), false);
    }

    internal BuildSheetView(Guid id)
    {
        SheetId = id;
        InitializeComponent();
    }
}
