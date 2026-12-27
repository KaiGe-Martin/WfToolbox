using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class BuildSlotWindow : Window
{
    private readonly BuildSlot _original;
    private readonly bool _edit;
    public BuildSlot Result { get; private set; }
    internal bool OpenWiki { get; private set; }
    internal bool OpenPurchase { get; private set; }

    public BuildSlotWindow(BuildSlot slot, bool edit)
    {
        InitializeComponent();
        _original = Result = slot;
        _edit = edit;
        Title = slot.Label;
        AppDialog.StyleWindow(this);
        CardName.IsReadOnly = !edit;
        Native.IsEnabled = Socket.IsEnabled = Ranks.IsEnabled = edit;
        Native.ItemsSource = IncludeLegacy(BuildPolarity.CardChoices, slot.Native);
        var socket = BuildPolarity.Resolve(slot.Socket, true);
        Socket.ItemsSource = IncludeLegacy(BuildPolarity.SocketChoices, socket);
        PolarityFields.Visibility = slot.IsArcane ? Visibility.Collapsed : Visibility.Visible;
        if (slot.IsArcane) RankTitle.Text = "赋能等级";
        CardName.Text = slot.Name;
        SetRanks(slot.Mod, slot.Rank);
        Native.SelectedItem = slot.Native;
        Socket.SelectedItem = socket;
        Accept.Content = edit ? "保存槽位" : "关闭";
        MissingActions.Visibility = slot.MissingFromInventory ? Visibility.Visible : Visibility.Collapsed;
    }

    private static BuildPolarity[] IncludeLegacy(BuildPolarity[] choices, BuildPolarity value) =>
        choices.Contains(value) ? choices : [..choices, value];

    private void SetRanks(BuildMod? mod, int? rank)
    {
        int max = Math.Clamp(mod?.MaxRank ?? (_original.IsArcane ? 5 : 10),0,10);
        Ranks.ItemsSource = new[] { "未知" }.Concat(Enumerable.Range(0,max+1).Select(n => n.ToString())).ToList();
        Ranks.SelectedIndex = rank >= 0 && rank <= max ? rank.Value + 1 : 0;
    }

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        MissingActions.Visibility = _original is { MissingFromInventory: true } && CardName.Text == _original.Name
            ? Visibility.Visible : Visibility.Collapsed;
        var mod = BuildModCatalog.Find(CardName.Text);
        Native.SelectedItem = BuildPolarity.Resolve(mod?.PolarityText ?? "", false);
        SetRanks(mod,null);
        Stats.Text = mod?.Stats is { Length: > 0 } effect ? "满级参考\n" + effect : "";
    }

    private void Wiki_Click(object sender, RoutedEventArgs e) { OpenWiki = true; Close(); }
    private void Purchase_Click(object sender, RoutedEventArgs e) { OpenPurchase = true; Close(); }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (_edit)
        {
            string name = CardName.Text.Trim();
            var mod = BuildModCatalog.Find(name);
            var native = (Native.SelectedItem as BuildPolarity)?.Value ?? "";
            var socket = (Socket.SelectedItem as BuildPolarity)?.Value ?? "";
            int? rank = Ranks.SelectedIndex > 0 ? Ranks.SelectedIndex-1 : null;
            bool changed = name != _original.Name || native != _original.Native.Value || socket != _original.Socket || rank != _original.Rank;
            Result = _original with { Name = mod?.Name ?? name, Review = false, Socket = socket, Rank = rank,
                ObservedCost = changed ? null : _original.ObservedCost,
                CardPolarity = native == mod?.PolarityText ? "" : native.Length == 0 && mod != null ? "未知" : native };
        }
        this.Accept();
    }
}
