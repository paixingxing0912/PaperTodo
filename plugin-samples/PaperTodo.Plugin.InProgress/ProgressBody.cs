using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PaperTodo.Plugin;

namespace PaperTodo.InProgress;

internal sealed partial class ProgressBody : IPaperBodySession, IPaperMiniViewProvider
{
    private readonly PaperBodyContext context;
    private readonly Labels labels;
    private readonly ScrollViewer view = CreateList();
    private ScrollViewer? mini;
    private PaperBodyTheme theme;
    private Row[] rows = [];
    private bool failed, disposed, initialized;
    public FrameworkElement View => view;

    public ProgressBody(PaperBodyContext context)
    {
        this.context = context;
        labels = Labels.For(context.UiLanguage);
        theme = context.Theme;
        view.Loaded += Loaded;
    }

    private static ScrollViewer CreateList() => new()
    {
        Background = Brushes.Transparent,
        Content = new StackPanel { Margin = new Thickness(6.4, 3.2, 5.6, 3.2) },
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FocusVisualStyle = null
    };

    public PaperMiniViewSize PreferredMiniViewSize => new(270, 156);

    public FrameworkElement CreateMiniView(PaperMiniViewContext context)
    {
        // The edge host caches a separate tree. Only the task snapshot is shared.
        mini = CreateList();
        DrawList(mini, context.Theme);
        return mini;
    }

    public void OnMiniViewVisibilityChanged(bool visible)
    {
        if (visible) Send(new Command("refresh"));
    }

    private void Loaded(object sender, RoutedEventArgs args) => Send(new Command("refresh"));

    private void Send(Command command)
    {
        if (disposed) return;
        if (!context.Runtime.Post(JsonSerializer.SerializeToElement(command)))
        {
            failed = true;
            Draw();
        }
    }

    public bool OnRuntimeMessage(JsonElement message)
    {
        if (disposed || message.Deserialize<Snapshot>() is not { } snapshot) return false;
        if (initialized && failed == snapshot.Failed && rows.SequenceEqual(snapshot.Rows))
            return true;
        initialized = true;
        failed = snapshot.Failed;
        rows = snapshot.Rows;
        Draw(snapshot.Completed);
        return true;
    }

    public void OnPresentationChanged(bool visible)
    {
        if (visible && view.IsLoaded) Send(new Command("refresh"));
    }

    public void OnThemeChanged(PaperBodyTheme value)
    {
        theme = value;
        Draw();
    }

    public void OnTypographyChanged(PaperBodyTheme value) => OnThemeChanged(value);

    private static SolidColorBrush BrushOf(string color) =>
        new((Color)ColorConverter.ConvertFromString(color));

    private void Draw(string? completed = null)
    {
        CancelInteractions();
        DrawList(view, theme, completed);
        if (mini != null) DrawList(mini, theme, completed);
    }

    private void DrawList(ScrollViewer surface, PaperBodyTheme palette, string? completed = null)
    {
        double Scale(double size) => size * palette.FontScale;
        var list = (StackPanel)surface.Content;
        var retiring = completed != null && surface.IsVisible && SystemParameters.ClientAreaAnimation
            ? list.Children.OfType<Grid>().FirstOrDefault(row => Equals(row.Tag, completed)) : null;
        var index = retiring == null ? -1 : list.Children.IndexOf(retiring);
        list.Children.Clear();
        surface.FontFamily = new FontFamily(palette.FontFamily);
        surface.FontSize = Scale(13);
        var ink = BrushOf(palette.TextColor);
        var weak = BrushOf(palette.WeakTextColor);
        var source = BrushOf(palette.WeakTextColor);
        source.Opacity = .8;
        var accent = BrushOf(palette.AccentColor);
        if (failed)
        {
            list.Children.Add(ActionButton(new TextBlock { Text = labels.Retry, Foreground = weak },
                labels.Retry, new Command("refresh")));
            return;
        }
        if (rows.Length == 0 && retiring == null)
        {
            list.Children.Add(new TextBlock
            {
                Text = labels.Empty, TextWrapping = TextWrapping.Wrap, Foreground = weak,
                Margin = new Thickness(6, 10, 6, 0), FontSize = Scale(12)
            });
            return;
        }

        foreach (var row in rows)
        {
            var grid = new Grid { Margin = new Thickness(2, 0, 2, 0), Tag = row.Key,
                Background = Brushes.Transparent, MinHeight = Scale(38) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Scale(22)) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Scale(24)) });
            var sortable = surface == view && rows.Length > 1;
            if (sortable) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Scale(20)) });

            var outline = BrushOf(palette.WeakTextColor);
            outline.Opacity = .6;
            var box = new Border
            {
                BorderThickness = new Thickness(Scale(1.5)), BorderBrush = outline,
                Width = Scale(16), Height = Scale(16), CornerRadius = new CornerRadius(Scale(4)),
                SnapsToDevicePixels = true
            };
            var done = ActionButton(box, labels.Done, new Command("done", row.Key));
            done.MouseEnter += (_, _) =>
            {
                box.BorderBrush = accent;
                box.Background = new SolidColorBrush(accent.Color) { Opacity = .12 };
            };
            done.MouseLeave += (_, _) => { box.BorderBrush = outline; box.Background = null; };
            grid.Children.Add(done);

            var text = new StackPanel { Margin = new Thickness(Scale(2), Scale(5), Scale(4), Scale(5)),
                VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = row.Title, TextWrapping = TextWrapping.Wrap, Foreground = ink
            });
            if (!string.IsNullOrWhiteSpace(row.Source))
                text.Children.Add(new TextBlock
                {
                    Text = row.Source, TextTrimming = TextTrimming.CharacterEllipsis,
                    FontSize = Scale(10), Foreground = source, Margin = new Thickness(0, 2, 0, 0)
                });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var minus = new TextBlock { Text = "−", FontSize = Scale(16), Foreground = weak };
            var remove = ActionButton(minus, labels.RemoveHint, new Command("remove", row.Key));
            remove.MouseEnter += (_, _) => minus.Foreground = accent;
            remove.MouseLeave += (_, _) => minus.Foreground = weak;
            void Reveal()
            {
                remove.Opacity = grid.IsMouseOver || remove.IsKeyboardFocusWithin ? 1 : 0;
                remove.IsHitTestVisible = remove.Opacity > 0;
            }
            grid.MouseEnter += (_, _) => Reveal();
            grid.MouseLeave += (_, _) => Reveal();
            remove.IsKeyboardFocusWithinChanged += (_, _) => Reveal();
            Reveal();
            Grid.SetColumn(remove, 2);
            grid.Children.Add(remove);
            if (sortable) AttachHandle(grid, row.Key, weak, accent);
            list.Children.Add(grid);
        }
        if (retiring != null)
            AnimateCompletion(list, retiring, Math.Min(index, list.Children.Count), accent);
    }

    private void AnimateCompletion(StackPanel list, Grid row, int index, Brush accent)
    {
        row.IsEnabled = false;
        row.IsHitTestVisible = false;
        var text = (StackPanel)row.Children[1];
        ((TextBlock)text.Children[0]).TextDecorations = TextDecorations.Strikethrough;
        var check = (Border)((Button)row.Children[0]).Content;
        check.Background = check.BorderBrush = accent;
        check.Child = new TextBlock { Text = "✓", Foreground = BrushOf(theme.PaperColor),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            FontSize = 10 * theme.FontScale };
        list.Children.Insert(index, row);
        row.MinHeight = 0;
        row.ClipToBounds = true;
        var delay = TimeSpan.FromMilliseconds(220);
        var duration = new Duration(TimeSpan.FromMilliseconds(180));
        var fade = new DoubleAnimation(.75, 0, duration) { BeginTime = delay };
        fade.Completed += (_, _) =>
        {
            if (disposed || row.Parent != list) return;
            list.Children.Remove(row);
            if (rows.Length == 0) Draw();
        };
        row.BeginAnimation(UIElement.OpacityProperty, fade);
        row.BeginAnimation(FrameworkElement.HeightProperty,
            new DoubleAnimation(row.ActualHeight, 0, duration) { BeginTime = delay });
    }

    private Button ActionButton(FrameworkElement content, string label, Command command)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        var button = new Button
        {
            Content = content, ToolTip = label, Cursor = Cursors.Hand,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = border },
            VerticalAlignment = VerticalAlignment.Center, MinHeight = 24 * theme.FontScale
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => Send(command);
        return button;
    }

    public void Dispose()
    {
        CancelInteractions();
        disposed = true;
        view.Loaded -= Loaded;
    }
}
