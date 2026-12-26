using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

// Compact original dashboard card; history is bounded and held only in memory.
internal sealed class TelemetryCard : Border
{
    private readonly TextBlock value;
    private readonly Polyline trace;
    private readonly Queue<double?> samples = new();
    private readonly Viewbox graph;
    private const int Capacity = 48;

    internal TelemetryCard(string title, Color color)
    {
        CornerRadius = new CornerRadius(12);
        Background = new SolidColorBrush(Color.FromRgb(28, 29, 37));
        BorderBrush = new SolidColorBrush(Color.FromRgb(51, 54, 66));
        BorderThickness = new Thickness(1);
        Padding = new Thickness(12);
        Margin = new Thickness(0, 4, 0, 4);
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, Foreground = Brushes.Silver, FontSize = 12 });
        value = new TextBlock { Text = "Waiting for readings", Foreground = Brushes.White, FontSize = 19,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 6), TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(value);
        var canvas = new Canvas { Width = 240, Height = 32, ClipToBounds = true };
        foreach (var y in new[] { 1d, 16d, 31d })
        {
            var line = new Line { X1 = 0, X2 = 240, Y1 = y, Y2 = y,
                Stroke = new SolidColorBrush(Color.FromRgb(55, 58, 69)), StrokeThickness = 0.7 };
            canvas.Children.Add(line);
        }
        trace = new Polyline { Stroke = new SolidColorBrush(color), StrokeThickness = 1.8,
            StrokeLineJoin = PenLineJoin.Round };
        canvas.Children.Add(trace);
        graph = new Viewbox { Stretch = Stretch.Fill, Height = 32, Child = canvas };
        stack.Children.Add(graph);
        Child = stack;
    }

    internal void Clear(string message)
    {
        samples.Clear();
        trace.Points.Clear();
        value.Text = message;
        graph.Visibility = Visibility.Collapsed;
    }

    internal void Add(double? percent, string label)
    {
        value.Text = label;
        if (percent is not { } reading || !double.IsFinite(reading))
        {
            // Do not bridge missing readings with a made-up line.
            samples.Clear();
            trace.Points.Clear();
            graph.Visibility = Visibility.Collapsed;
            return;
        }
        samples.Enqueue(Math.Clamp(reading, 0, 100));
        while (samples.Count > Capacity) samples.Dequeue();
        var points = new PointCollection();
        int offset = Capacity - samples.Count;
        foreach (double? sample in samples)
            points.Add(new Point(240d * offset++ / (Capacity - 1), 31 - 30 * sample!.Value / 100));
        trace.Points = points;
        graph.Visibility = Visibility.Visible;
    }
}
