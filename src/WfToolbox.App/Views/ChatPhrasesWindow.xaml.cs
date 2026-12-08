using System.Windows;
using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class ChatPhrasesWindow : Window
{
    private readonly AppSettings _settings;
    private int _editing = -1;
    private sealed record PhraseRow(int Index,string Text);

    public ChatPhrasesWindow(AppSettings settings)
    {
        _settings=settings;
        InitializeComponent();
        RefreshPhrases();
    }

    private void RefreshPhrases() =>
        Phrases.ItemsSource=_settings.ChatPhrases.Select((text,index)=>new PhraseRow(index,text)).ToArray();

    private void StartEdit(int index)
    {
        _editing=index;
        Feedback.Text="";
        Phrase.Text=index<0 ? "" : _settings.ChatPhrases[index];
        Editor.Visibility=Visibility.Visible;
        Phrase.Focus();
        Phrase.SelectAll();
    }
    private void Title_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => DragMove();
    private void Close_Click(object sender,RoutedEventArgs e) => Close();

    private void Add_Click(object sender,RoutedEventArgs e)=>StartEdit(-1);
    private void Edit_Click(object sender,RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag:int index }) StartEdit(index);
    }
    private void Cancel_Click(object sender,RoutedEventArgs e)=>Editor.Visibility=Visibility.Collapsed;

    private void Save_Click(object sender,RoutedEventArgs e)
    {
        var text=Phrase.Text.Trim();
        if (text.Length==0) { Feedback.Text="请输入聊天内容。"; return; }
        if (_editing<0) _settings.ChatPhrases.Add(text);
        else _settings.ChatPhrases[_editing]=text;
        AppPaths.SaveSettings(_settings);
        Editor.Visibility=Visibility.Collapsed;
        RefreshPhrases();
        Feedback.Text="已保存";
    }
    private async void Copy_Click(object sender,RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag:string text })
            Feedback.Text=await WhisperClipboard.CopyAsync(text) ? "已复制，切回游戏即可粘贴。" : WhisperClipboard.Busy;
    }
}
