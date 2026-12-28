using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace EclipseDesktop
{
    // A StackPanel in the compact island; an adaptive, ordered card grid only in
    // the full desktop window. Existing live controls are never copied or reparented
    // during resize. The scroll host remains responsible for overflow.
    internal sealed class ControlCenterPage : StackPanel
    {
        private const double TwoColumnWidth = 710, Gap = 14;
        private bool desktop;
        private bool allowColumns = true;
        private readonly List<(UIElement First, UIElement? Second, double Height)> rows = new();
        internal bool DesktopLayout
        {
            get => desktop;
            set { if (desktop != value) { desktop = value; InvalidateMeasure(); } }
        }
        internal bool AllowColumns
        {
            get => allowColumns;
            set { if (allowColumns != value) { allowColumns = value; InvalidateMeasure(); } }
        }

        private static readonly DependencyProperty FullWidthProperty = DependencyProperty.RegisterAttached(
            "FullWidth", typeof(bool), typeof(ControlCenterPage),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
        internal static void FullWidth(UIElement element) => element.SetValue(FullWidthProperty, true);
        private static bool CanPair(UIElement element) => element is Border && !(bool)element.GetValue(FullWidthProperty);
        private bool GridMode(double width) => desktop && allowColumns && double.IsFinite(width) && width >= TwoColumnWidth;

        protected override Size MeasureOverride(Size available)
        {
            rows.Clear();
            if (!GridMode(available.Width)) return base.MeasureOverride(available);
            var visible = new List<UIElement>();
            foreach (UIElement child in InternalChildren)
                if (child.Visibility != Visibility.Collapsed) visible.Add(child);

            double height = 0, half = (available.Width - Gap) / 2;
            for (int i = 0; i < visible.Count; i++)
            {
                var first = visible[i];
                UIElement? second = null;
                if (CanPair(first) && i + 1 < visible.Count && CanPair(visible[i + 1]))
                    second = visible[++i];
                first.Measure(new Size(second == null ? available.Width : half, double.PositiveInfinity));
                second?.Measure(new Size(half, double.PositiveInfinity));
                double rowHeight = Math.Max(first.DesiredSize.Height, second?.DesiredSize.Height ?? 0);
                rows.Add((first, second, rowHeight));
                height += rowHeight;
            }
            return new Size(available.Width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            if (!desktop || !allowColumns || rows.Count == 0) return base.ArrangeOverride(final);
            double y = 0, half = Math.Max(0, (final.Width - Gap) / 2);
            foreach (var row in rows)
            {
                // Set each card to its natural height; never truncate longer rows.
                row.First.Arrange(new Rect(0, y, row.Second == null ? final.Width : half, row.First.DesiredSize.Height));
                if (row.Second != null)
                    row.Second.Arrange(new Rect(half + Gap, y, half, row.Second.DesiredSize.Height));
                y += row.Height;
            }
            return final;
        }
    }

    internal static class ControlCenterChrome
    {
        internal static readonly Brush Canvas = Brush(16, 18, 25);
        internal static readonly Brush Rail = Brush(22, 25, 34);
        internal static readonly Brush Line = Brush(44, 48, 63);
        internal static readonly Brush Muted = Brush(164, 172, 190);
        private static readonly Brush White = Brush(244, 245, 251);
        private static readonly Brush Accent = Brush(181, 165, 255);
        private static Brush Brush(byte r, byte g, byte b)
        {
            var bsh = new SolidColorBrush(Color.FromRgb(r, g, b)); bsh.Freeze(); return bsh;
        }

        internal static Grid Create(Grid body, string version)
        {
            var root = new Grid { Background = Canvas, UseLayoutRounding = true, SnapsToDevicePixels = true };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var gradient = new LinearGradientBrush(Color.FromRgb(40, 35, 65), Color.FromRgb(23, 26, 36), new Point(0, 0), new Point(1, 1));
            gradient.Freeze();
            var header = new Border
            {
                Background = gradient, BorderBrush = Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 11, 18, 11),
                Margin = new Thickness(18, 14, 18, 14)
            };
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new Border
            {
                Width = 42, Height = 42, CornerRadius = new CornerRadius(12),
                Background = Brush(89, 70, 157), Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock { Text = "☾", Foreground = White, FontSize = 29,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            headerGrid.Children.Add(icon);
            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new TextBlock { Text = "Eclipse Control Center", Foreground = White, FontSize = 22,
                FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            title.Children.Add(new TextBlock { Text = "Desktop settings", Foreground = Muted, FontSize = 12,
                Margin = new Thickness(0, 1, 0, 0) });
            Grid.SetColumn(title, 1); headerGrid.Children.Add(title);
            var release = new TextBlock { Text = "Beta  " + version, Foreground = Accent, FontSize = 12, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            Grid.SetColumn(release, 2); headerGrid.Children.Add(release);
            header.Child = headerGrid;
            root.Children.Add(header);
            Grid.SetRow(body, 1); root.Children.Add(body);
            return root;
        }

        internal static Border RailBackdrop() => new Border
        {
            Background = Rail, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), IsHitTestVisible = false
        };
        internal static Border FooterBackdrop() => new Border
        {
            Background = Canvas, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0), IsHitTestVisible = false
        };

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        internal static void ApplyDarkTitleBar(Window window)
        {
            try
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                int enable = 1;
                if (handle != IntPtr.Zero && DwmSetWindowAttribute(handle, 20, ref enable, sizeof(int)) != 0)
                    _ = DwmSetWindowAttribute(handle, 19, ref enable, sizeof(int));
            }
            catch { /* Windows theme / version support is optional. */ }
        }

        // Real WPF measurement at both desktop and compact widths, independent of a
        // production owner entitlement or authentication session.
        internal static string SelfTest()
        {
            var page = new ControlCenterPage();
            var a = new Border { Height = 86 }; var b = new Border { Height = 110 };
            var full = new Border { Height = 72 }; var c = new Border { Height = 50 };
            page.Children.Add(a); page.Children.Add(b); page.Children.Add(full); page.Children.Add(c);
            ControlCenterPage.FullWidth(full);
            void Measure(double width)
            {
                page.Measure(new Size(width, double.PositiveInfinity));
                page.Arrange(new Rect(new Point(), page.DesiredSize));
            }
            Rect Slot(FrameworkElement e) => LayoutInformation.GetLayoutSlot(e);
            void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
            Measure(860);
            Check(Slot(b).Y >= Slot(a).Bottom - 1 && Slot(b).X == 0, "Compact page must remain a single column.");
            page.DesktopLayout = true; Measure(860);
            Check(Math.Abs(Slot(a).Y - Slot(b).Y) < 1 && Slot(b).X > 400, "Desktop cards must align side by side.");
            Check(Slot(full).Width >= 859 && Slot(full).Y >= Slot(b).Bottom - 1, "Wide card must span both columns.");
            Check(Slot(c).Width >= 859 && Slot(c).Y >= Slot(full).Bottom - 1, "Unpaired cards must fill the row.");
            Measure(580);
            Check(Slot(b).X == 0 && Slot(b).Y >= Slot(a).Bottom - 1, "Narrow desktop must return to one column.");
            page.DesktopLayout = false; Measure(860);
            Check(Slot(b).X == 0 && page.Children.Count == 4 && ReferenceEquals(page.Children[0], a), "Compact mode did not preserve controls.");
            var body = new Grid();
            var root = Create(body, "6.1.8.45");
            root.Measure(new Size(1180, 760)); root.Arrange(new Rect(0, 0, 1180, 760));
            Check(body.ActualHeight > 625 && body.ActualHeight < 760 && body.ActualWidth == 1180, "Desktop chrome did not reserve a bounded content viewport.");
            root.Children.Remove(body);
            Check(body.Parent == null, "Desktop content could not return to island.");
            return "Control Center: responsive two-column layout, full-width rows, narrow fallback, preserved control instances and bounded desktop viewport passed.";
        }
    }
}
