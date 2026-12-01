using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using PoeRedux.ViewModels;

namespace PoeRedux.Views;

public partial class ColorModsView : UserControl
{
    public ColorModsView() => InitializeComponent();

    private void OnGroupChipClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ModLineViewModel line } button)
            return;

        var flyout = new Flyout { Placement = PlacementMode.LeftEdgeAlignedTop };
        var stack = new StackPanel();
        foreach (var group in line.Groups)
        {
            var item = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Classes = { "text" },
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Children =
                    {
                        new Border
                        {
                            Width = 12,
                            Height = 12,
                            CornerRadius = new CornerRadius(2),
                            Background = group.Brush,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                        new TextBlock
                        {
                            Text = group.Name,
                            Foreground = group.Brush,
                            FontWeight = FontWeight.SemiBold,
                        },
                    },
                },
            };
            item.Click += (_, _) =>
            {
                line.SetGroupCommand.Execute(group);
                flyout.Hide();
            };
            stack.Children.Add(item);
        }

        flyout.Content = stack;
        flyout.ShowAt(button);
    }
}
