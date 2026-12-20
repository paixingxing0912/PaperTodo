using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PaperTodo.InProgress;

internal sealed partial class ProgressBody
{
    private FrameworkElement? grip;
    private Grid? moving;
    private Border? marker;
    private string? before;
    private DispatcherTimer? scroll;

    private void AttachHandle(Grid grid, string key, Brush weak, Brush accent)
    {
        var handle = new TextBlock
        {
            Text = "≡", FontSize = 14 * theme.FontScale, Foreground = weak, Opacity = .65,
            Background = Brushes.Transparent, Cursor = Cursors.SizeNS, ToolTip = labels.Drag,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 4, 0, 4)
        };
        AutomationProperties.SetName(handle, labels.Drag);
        Grid.SetColumn(handle, 3);
        grid.Children.Add(handle);
        handle.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!handle.CaptureMouse()) return;
            grip = handle;
            moving = grid;
            grid.Opacity = .55;
            marker = new Border { Background = accent, Height = 2, IsHitTestVisible = false };
            Grid.SetColumnSpan(marker, 4);
            scroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            scroll.Tick += ScrollAtEdge;
            scroll.Start();
            LocateTarget();
        };
        handle.MouseMove += (_, _) => { if (grip == handle) LocateTarget(); };
        handle.LostMouseCapture += (_, _) => { if (grip == handle) CancelInteractions(); };
        handle.MouseLeftButtonUp += (_, e) =>
        {
            if (grip != handle) return;
            e.Handled = true;
            LocateTarget();
            var target = before;
            var apply = marker?.Parent != null;
            CancelInteractions();
            if (apply) Send(new Command("move", key, target));
        };
    }

    private void ScrollAtEdge(object? sender, EventArgs args)
    {
        var y = Mouse.GetPosition(view).Y;
        if (y < 18) view.ScrollToVerticalOffset(view.VerticalOffset - 10);
        else if (y > view.ActualHeight - 18) view.ScrollToVerticalOffset(view.VerticalOffset + 10);
        else return;
        LocateTarget();
    }

    private void LocateTarget()
    {
        if (marker == null || moving == null) return;
        if (marker.Parent is Grid previous) previous.Children.Remove(marker);
        var point = Mouse.GetPosition(view);
        if (point.X < 0 || point.X > view.ActualWidth || point.Y < 0 || point.Y > view.ActualHeight) return;
        var list = (StackPanel)view.Content;
        Grid? last = null;
        before = null;
        foreach (var row in list.Children.OfType<Grid>())
        {
            if (row == moving || !row.IsEnabled) continue;
            last = row;
            if (Mouse.GetPosition(row).Y < row.ActualHeight / 2)
            {
                before = (string)row.Tag;
                break;
            }
        }
        if (last == null) return;
        marker.VerticalAlignment = before == null ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        last.Children.Add(marker);
    }

    public void CancelInteractions()
    {
        scroll?.Stop();
        scroll = null;
        if (marker?.Parent is Grid parent) parent.Children.Remove(marker);
        marker = null;
        if (moving != null) moving.Opacity = 1;
        moving = null;
        var handle = grip;
        grip = null;
        handle?.ReleaseMouseCapture();
    }
}
