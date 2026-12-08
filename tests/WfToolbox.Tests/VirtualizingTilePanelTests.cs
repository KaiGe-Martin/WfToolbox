using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using WfToolbox.App.Views;
using Xunit;
using Size = System.Windows.Size;

namespace WfToolbox.Tests;

public class VirtualizingTilePanelTests
{
    [Fact]
    public void ScrollingThroughManyItems_NeverDropsVisibleContainers()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var itemsControl = (ItemsControl)XamlReader.Parse("""
                    <ItemsControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                                  xmlns:views="clr-namespace:WfToolbox.App.Views;assembly=WfToolbox"
                                  VirtualizingPanel.IsVirtualizing="True"
                                  VirtualizingPanel.VirtualizationMode="Recycling"
                                  ScrollViewer.CanContentScroll="True">
                        <ItemsControl.Template>
                            <ControlTemplate TargetType="ItemsControl">
                                <ScrollViewer CanContentScroll="True">
                                    <ItemsPresenter/>
                                </ScrollViewer>
                            </ControlTemplate>
                        </ItemsControl.Template>
                        <ItemsControl.ItemsPanel>
                            <ItemsPanelTemplate>
                                <views:VirtualizingTilePanel Columns="3" EstimatedRowHeight="150"/>
                            </ItemsPanelTemplate>
                        </ItemsControl.ItemsPanel>
                        <ItemsControl.ItemTemplate>
                            <DataTemplate>
                                <Border Height="140"><TextBlock Text="{Binding}"/></Border>
                            </DataTemplate>
                        </ItemsControl.ItemTemplate>
                    </ItemsControl>
                    """);

                itemsControl.ItemsSource = Enumerable.Range(0, 120).Select(i => $"Item {i}").ToList();
                itemsControl.Measure(new Size(900, 500));
                itemsControl.Arrange(new Rect(0, 0, 900, 500));
                itemsControl.UpdateLayout();

                var panel = FindVisualChild<VirtualizingTilePanel>(itemsControl);
                Assert.NotNull(panel);
                Assert.True(panel!.Children.Count >= 9, $"Initial realized children too few: {panel.Children.Count}");

                foreach (double offset in new[] { 150.0, 450.0, 1200.0, 2800.0, 4800.0, 600.0, 0.0 })
                {
                    panel.SetVerticalOffset(offset);
                    itemsControl.Measure(new Size(900, 500));
                    itemsControl.Arrange(new Rect(0, 0, 900, 500));
                    itemsControl.UpdateLayout();
                    Assert.True(panel.Children.Count >= 9,
                        $"Blank scroll detected at offset={offset}: only {panel.Children.Count} children realized");
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindVisualChild<T>(child) is T nested) return nested;
        }
        return null;
    }
}
