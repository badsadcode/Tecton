using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tecton.App.Panels;

/// <summary>Small modal questions. Returns the label of the button pressed, or null when the dialog was closed.</summary>
public static class Dialogs
{
    public static async Task<string?> Ask(Window owner, string title, string message, params string[] buttons)
    {
        string? result = null;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var dlg = new Window
        {
            Title = title, Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(22),
                Children =
                {
                    new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) },
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = PropertiesPanel.Res("FgBrush") },
                    row,
                },
            },
        };
        for (var i = 0; i < buttons.Length; i++)
        {
            var label = buttons[i];
            var b = new Button { Content = label, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (i == 0) b.Classes.Add("accent");
            b.Click += (_, _) => { result = label; dlg.Close(); };
            row.Children.Add(b);
        }
        await dlg.ShowDialog(owner);
        return result;
    }
}
