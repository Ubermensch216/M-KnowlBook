using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using KnowlBook.Core;

namespace KnowlBook.App;

/// <summary>Small helpers so screens can be written in code (no XAML), in one consistent look.</summary>
internal static class Ui
{
    public static readonly FontFamily Font = new("Malgun Gothic, Segoe UI");
    public static readonly Brush Ink = Hex("#1F2328"), Muted = Hex("#656D76"), Line = Hex("#D8DEE4"), Paper = Hex("#FFFFFF"),
        Shade = Hex("#F6F8FA"), Accent = Hex("#2F6F4E"), AccentSoft = Hex("#E6F2EC"), Warn = Hex("#9A3412"), WarnSoft = Hex("#FFF1E7"),
        AiInk = Hex("#6B46C1"), AiSoft = Hex("#F3EEFF");

    public static SolidColorBrush Hex(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    public static TextBlock T(string text, double size = 14, bool bold = false, Brush? color = null, bool wrap = true) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = color ?? Ink,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, Margin = new Thickness(0, 2, 0, 2),
    };

    public static TextBlock H1(string text) => new() { Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 0, 0, 12) };
    public static TextBlock H2(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ink, Margin = new Thickness(0, 14, 0, 6) };
    public static TextBlock Note(string text) => T(text, 12.5, false, Muted);

    public static TextBox Box(string text = "", bool multi = false, double minHeight = 0, string hint = "")
    {
        var tb = new TextBox
        {
            Text = text, FontSize = 14, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 2, 0, 6), BorderBrush = Line,
            TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, AcceptsReturn = multi, VerticalScrollBarVisibility = multi ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
            MinHeight = minHeight > 0 ? minHeight : multi ? 64 : 0, ToolTip = hint.Length > 0 ? hint : null,
        };
        if (hint.Length > 0) Placeholder(tb, hint);
        return tb;
    }

    /// <summary>A grey hint shown while the box is empty.</summary>
    public static void Placeholder(TextBox tb, string hint)
    {
        var brush = new VisualBrush(new TextBlock { Text = hint, Foreground = Brushes.Gray, FontSize = tb.FontSize, Margin = new Thickness(6, 4, 0, 0) })
        { AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, Stretch = Stretch.None };
        void Update() => tb.Background = tb.Text.Length == 0 ? brush : Paper;
        tb.TextChanged += (_, _) => Update();
        Update();
    }

    public static Button Btn(string text, Action onClick, bool primary = false)
    {
        var b = new Button
        {
            Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 4, 8, 4), FontSize = 13.5, Cursor = Cursors.Hand,
            Background = primary ? Accent : Shade, Foreground = primary ? Brushes.White : Ink, BorderBrush = primary ? Accent : Line,
        };
        b.Click += (_, _) => Guard(onClick);
        return b;
    }

    public static Button BtnAsync(string text, Func<Task> onClick, bool primary = false)
    {
        Button? b = null;
        b = Btn(text, async () =>
        {
            b!.IsEnabled = false;
            try { await onClick(); }
            catch (Exception ex) { Show(ex); }
            finally { b.IsEnabled = true; }
        }, primary);
        return b;
    }

    public static void Guard(Action work)
    {
        try { work(); }
        catch (Exception ex) { Show(ex); }
    }

    public static void Show(Exception ex)
    {
        string msg = ex is Data.RuleException or Ai.AiException or InvalidOperationException ? ex.Message : "문제가 생겼습니다: " + ex.Message;
        MessageBox.Show(Application.Current?.MainWindow!, msg, "Knowledge Book", MessageBoxButton.OK, ex is Data.RuleException ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static StackPanel Col(params UIElement[] children)
    {
        var p = new StackPanel();
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    public static Border Card(UIElement child, Brush? bg = null, Brush? border = null) => new()
    {
        Child = child, Background = bg ?? Paper, BorderBrush = border ?? Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 4, 0, 8),
    };

    public static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(24, 18, 24, 24),
    };

    public static ComboBox Combo<T>(IEnumerable<T> items, Func<T, string> label, T? selected = default)
    {
        var cb = new ComboBox { FontSize = 13.5, Margin = new Thickness(0, 2, 8, 6), MinWidth = 140 };
        foreach (var it in items)
        {
            var item = new ComboBoxItem { Content = label(it), Tag = it };
            cb.Items.Add(item);
            if (Equals(it, selected)) cb.SelectedItem = item;
        }
        if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
        return cb;
    }

    public static T? Picked<T>(ComboBox cb) => cb.SelectedItem is ComboBoxItem { Tag: T t } ? t : default;

    /// <summary>A small coloured label: who wrote a sentence (P6).</summary>
    public static Border AuthorTag(string author) => new()
    {
        Child = new TextBlock { Text = Author.Label(author), FontSize = 11, Foreground = author is Author.Ai ? AiInk : author is Author.AiEdited ? AiInk : Accent },
        Background = author is Author.Ai or Author.AiEdited ? AiSoft : AccentSoft, CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 1, 5, 1),
        Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    public static UIElement Labeled(string label, UIElement field, string? help = null)
    {
        var p = new StackPanel { Margin = new Thickness(0, 4, 0, 2) };
        p.Children.Add(T(label, 13, true));
        if (help is not null) p.Children.Add(Note(help));
        p.Children.Add(field);
        return p;
    }

    public static string? Ask(Window owner, string title, string prompt, string initial = "", bool multi = false)
    {
        var box = Box(initial, multi, multi ? 120 : 0);
        string? result = null;
        var w = Dialog(owner, title, 480);
        var ok = Btn("확인", () => { result = box.Text; w.DialogResult = true; }, true);
        ok.IsDefault = !multi;
        w.Content = new StackPanel { Margin = new Thickness(16), Children = { T(prompt), box, Row(ok, Btn("취소", () => w.DialogResult = false)) } };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? result : null;
    }

    public static Window Dialog(Window? owner, string title, double width, double? height = null) => new()
    {
        Title = title, Width = width, SizeToContent = height is null ? SizeToContent.Height : SizeToContent.Manual, Height = height ?? double.NaN,
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, Owner = owner,
        FontFamily = Font, Background = Paper, ShowInTaskbar = false, ResizeMode = ResizeMode.CanResizeWithGrip,
    };

    public static bool Confirm(string message) =>
        MessageBox.Show(Application.Current.MainWindow!, message, "Knowledge Book", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public static ListBox List(double height = 260) => new()
    {
        Height = height, FontSize = 13.5, BorderBrush = Line, Margin = new Thickness(0, 4, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };

    public static ListBoxItem Item(string text, object tag, Brush? color = null) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = color ?? Ink }, Tag = tag, Padding = new Thickness(6, 4, 6, 4),
    };

    public static Grid TwoColumns(UIElement left, UIElement right, double leftStar = 1, double rightStar = 1)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftStar, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightStar, GridUnitType.Star) });
        Grid.SetColumn(left, 0); Grid.SetColumn(right, 2);
        g.Children.Add(left); g.Children.Add(right);
        return g;
    }

    public static string Pct(double v) => double.IsNaN(v) ? "—" : $"{v * 100:0}%";
}
