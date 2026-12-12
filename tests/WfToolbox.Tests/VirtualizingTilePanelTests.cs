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
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.1)]
    [InlineData(1.25)]
    [InlineData(1.375)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void ScrollTextStaysOnDevicePixels(double scale)
    {
        for (double y = 0; y < 115; y += 0.17)
        {
            double pixels = SmoothScrollBehavior.AlignOffset(y, 200, scale) * scale;
            Assert.Equal(Math.Round(pixels), pixels, 8);
            Assert.InRange(Math.Abs(pixels - y * scale), 0, 0.500001);
        }
        Assert.Equal(115.3, SmoothScrollBehavior.AlignOffset(115.3, 115.3, scale));
    }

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

                itemsControl.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/WfToolbox;component/Views/Theme.xaml", UriKind.Relative)
                });
                itemsControl.ItemsSource = Enumerable.Range(0, 120).Select(i => $"Item {i}").ToList();
                itemsControl.Measure(new Size(900, 500));
                itemsControl.Arrange(new Rect(0, 0, 900, 500));
                itemsControl.UpdateLayout();

                var panel = FindVisualChild<VirtualizingTilePanel>(itemsControl);
                Assert.NotNull(panel);
                var viewer = FindVisualChild<ScrollViewer>(itemsControl);
                Assert.NotNull(viewer);
                Assert.Equal(TextHintingMode.Fixed, TextOptions.GetTextHintingMode(viewer));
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

                panel.AutoTwoColumnsBelowWidth = 750;
                itemsControl.ItemsSource = Enumerable.Range(0, 5000).ToList();
                foreach (var width in new[] { 900, 640, 900 })
                {
                    void Layout()
                    {
                        itemsControl.Measure(new Size(width, 500));
                        itemsControl.Arrange(new Rect(0, 0, width, 500));
                        itemsControl.UpdateLayout();
                    }
                    Layout();
                    panel.SetVerticalOffset(panel.ExtentHeight);
                    Layout();
                    var last = (FrameworkElement)itemsControl.ItemContainerGenerator.ContainerFromIndex(4999);
                    Assert.NotNull(last);
                    last.Height = 215;
                    Layout();
                    panel.SetVerticalOffset(panel.ExtentHeight);
                    Layout();
                    Assert.Equal(panel.ExtentHeight - panel.ViewportHeight, panel.VerticalOffset, 3);
                    Assert.Equal(panel.ViewportHeight, last.TranslatePoint(new Point(0, last.ActualHeight), panel).Y, 2);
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
