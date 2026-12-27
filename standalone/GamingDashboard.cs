using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

// One wide, bounded surface: every metric gets the same area, even when a status wraps.
internal sealed class GamingDashboard : StackPanel
{
    internal const double ExpandedWidth = 700, ExpandedHeight = 330;
    internal const string TemperaturePreference = "gamingLiveTemperature";
    private readonly UniformGrid cards = new() { Rows = 2, Columns = 5, Height = 176 };
    private readonly Dictionary<string, TextBlock> readings = new();
    private readonly TextBlock footer;
    internal TextBlock Game { get; }
    internal CheckBox Temperature { get; }
    internal TextBlock this[string metric] => readings[metric];

    internal GamingDashboard()
    {
        Margin = new Thickness(16, 4, 16, 12);
        UseLayoutRounding = true;
        Children.Add(new TextBlock {
            Text = "GAMING / LIVE", Foreground = Brushes.Silver, FontSize = 11,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(3, 0, 3, 2)
        });
        Game = new TextBlock {
            Text = "Ready to play", FontSize = 22, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(3, 0, 3, 8)
        };
        Children.Add(Game);

        // Performance in the first row, memory and adaptive profile in the second.
        Add("PRESENT FPS", "Successful DirectX present submissions per second.");
        Add("CPU LOAD");
        Add("CPU TEMP");
        Add("GPU ENGINE", "Peak GPU engine utilization across detected adapters.");
        Add("GPU TEMP");
        Add("FREE RAM");
        Add("RAM LOAD");
        Add("VRAM USED", "Dedicated GPU memory used across all adapters.");
        Add("SHARED GPU RAM");
        Add("PROFILE");
        Children.Add(cards);

        var bottom = new Grid { Margin = new Thickness(3, 9, 3, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer = new TextBlock {
            Text = "DirectX FPS · More sensors in Control Center", Foreground = Brushes.Silver,
            FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        bottom.Children.Add(footer);
        Temperature = new CheckBox {
            Content = "Enable live temperature sensors", Foreground = Brushes.White, FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = "Your choice is saved on this PC."
        };
        Grid.SetColumn(Temperature, 1);
        bottom.Children.Add(Temperature);
        Children.Add(bottom);
    }

    private void Add(string label, string? tooltip = null)
    {
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(new TextBlock {
            Text = label, Foreground = new SolidColorBrush(Color.FromRgb(192, 194, 204)),
            FontSize = 10.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        var value = new TextBlock {
            Text = "—", Foreground = Brushes.White, FontSize = 18,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0), ToolTip = tooltip
        };
        body.Children.Add(value);
        cards.Children.Add(new Border {
            Background = new SolidColorBrush(Color.FromArgb(205, 38, 39, 50)),
            CornerRadius = new CornerRadius(13), Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(3), Child = body, ToolTip = tooltip
        });
        readings.Add(label, value);
    }

    internal void BindTemperaturePreference(Dictionary<string, bool> prefs, Func<bool> save, Action<bool> applied)
    {
        bool SavedChoice() => prefs.TryGetValue(TemperaturePreference, out bool enabled) && enabled;
        Temperature.IsChecked = SavedChoice();
        Temperature.Click += (_, _) => {
            bool hadPreference = prefs.TryGetValue(TemperaturePreference, out bool previous);
            bool enabled = Temperature.IsChecked == true;
            prefs[TemperaturePreference] = enabled;
            if (!save())
            {
                if (hadPreference) prefs[TemperaturePreference] = previous;
                else prefs.Remove(TemperaturePreference);
                Temperature.IsChecked = SavedChoice();
                footer.Text = "Could not save temperature setting. Try again.";
                return;
            }
            footer.Text = "DirectX FPS · More sensors in Control Center";
            applied(enabled);
        };
    }

    internal static string SelfTest()
    {
        var dashboard = new GamingDashboard();
        dashboard.Game.Text = "Rocket League";
        dashboard["PRESENT FPS"].Text = "Access denied";
        dashboard["CPU LOAD"].Text = "100%";
        dashboard["CPU TEMP"].Text = "Driver needed";
        dashboard["GPU ENGINE"].Text = "100%";
        dashboard["GPU TEMP"].Text = "105 °C";
        dashboard["FREE RAM"].Text = "128.0 GB";
        dashboard["RAM LOAD"].Text = "100%";
        dashboard["VRAM USED"].Text = "48.0 GB";
        dashboard["SHARED GPU RAM"].Text = "64.0 GB";
        dashboard["PROFILE"].Text = "Reduced load";
        var content = new StackPanel();
        content.Children.Add(new Border { Height = 32 }); // Actual expanded tab strip height.
        content.Children.Add(dashboard);
        var frame = new Border { Width = ExpandedWidth, Height = ExpandedHeight, BorderThickness = new Thickness(1), Child = content };
        frame.Measure(new Size(ExpandedWidth, ExpandedHeight));
        frame.Arrange(new Rect(0, 0, ExpandedWidth, ExpandedHeight));
        frame.UpdateLayout();
        var dashboardBounds = dashboard.TransformToAncestor(frame).TransformBounds(new Rect(new Point(), dashboard.RenderSize));
        var footerBounds = dashboard.Temperature.TransformToAncestor(frame).TransformBounds(new Rect(new Point(), dashboard.Temperature.RenderSize));
        if (dashboardBounds.Bottom > ExpandedHeight - 1 || footerBounds.Bottom > ExpandedHeight - 1 ||
            footerBounds.Right > ExpandedWidth - 1 || dashboard.cards.Children.Count != 10)
            throw new InvalidOperationException($"Gaming panel did not fit: page {dashboardBounds}, footer {footerBounds}, frame {frame.RenderSize}.");
        double width = 0, height = 0;
        foreach (Border card in dashboard.cards.Children)
        {
            if (width == 0) { width = card.ActualWidth; height = card.ActualHeight; }
            if (width < 100 || height < 65 || Math.Abs(card.ActualWidth - width) > 1 || Math.Abs(card.ActualHeight - height) > 1)
                throw new InvalidOperationException($"Gaming tiles are not equally sized: {card.ActualWidth}x{card.ActualHeight}, expected {width}x{height}.");
            var body = (StackPanel)card.Child;
            body.Measure(new Size(card.ActualWidth - card.Padding.Left - card.Padding.Right, double.PositiveInfinity));
            if (body.DesiredSize.Height > card.ActualHeight - card.Padding.Top - card.Padding.Bottom + 1)
                throw new InvalidOperationException($"Gaming metric text was clipped: {((TextBlock)body.Children[0]).Text}; wanted {body.DesiredSize.Height}, actual {card.ActualHeight - card.Padding.Top - card.Padding.Bottom}.");
        }
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "eclipse-layout-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var prefs = new Dictionary<string, bool> { ["unrelated"] = true };
            bool applied = false, fail = false;
            bool Save() {
                if (fail) return false;
                System.IO.File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(prefs));
                return true;
            }
            Dictionary<string, bool> Reload() => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, bool>>(System.IO.File.ReadAllText(file))!;
            dashboard.BindTemperaturePreference(prefs, Save, value => applied = value);
            if (dashboard.Temperature.IsChecked != false) throw new InvalidOperationException("New temperature setting must remain opt-in.");
            dashboard.Temperature.IsChecked = true;
            dashboard.Temperature.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var restored = new GamingDashboard();
            restored.BindTemperaturePreference(Reload(), () => true, _ => {});
            if (!applied || restored.Temperature.IsChecked != true || !Reload()["unrelated"])
                throw new InvalidOperationException("Enabled temperature setting did not restore.");
            fail = true;
            dashboard.Temperature.IsChecked = false;
            dashboard.Temperature.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (dashboard.Temperature.IsChecked != true || !prefs[TemperaturePreference] || !applied)
                throw new InvalidOperationException("Failed write changed temperature preference.");
            fail = false;
            dashboard.Temperature.IsChecked = false;
            dashboard.Temperature.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (applied || Reload()[TemperaturePreference])
                throw new InvalidOperationException("Disabled temperature setting did not persist.");
        }
        finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
        return $"Gaming layout: 10 balanced cards ({width:0} × {height:0} DIPs); temperature on/off restoration and failed-save rollback passed.";
    }
}
