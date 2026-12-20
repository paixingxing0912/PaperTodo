using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PaperTodo.InProgress;
using PaperTodo.Plugin;

public interface ITestHost : IPaperTodoHostApi, IPaperPluginRuntimeTodoActions,
    IPaperPluginRuntimeState, IPaperPluginRuntimePapers, IPaperPluginRuntimeClient, IDisposable { }

public class Host : DispatchProxy
{
    public readonly List<TodoSnapshot> Todos = [
        new("a", "First", "1", "Task", false, 0, null, null, null),
        new("b", "Second", "1", "Task", false, 0, null, null, null)
    ];
    public string State = JsonSerializer.Serialize(new { keys = new[] { "[\"b\",\"1\"]" } });
    public IPaperBodySession Body = null!;
    public Action<PaperTodoActionInvocation> Click = null!;
    public Action<PaperPluginRuntimeEvent> Message = null!;
    public readonly List<UpdateTodoRequest> Updates = [];
    public bool RejectSave, RejectUpdate;
    public string Title = "Note1";
    public string? Capsule;
    public int Renames;
    public readonly Dictionary<string, string> Actions = new();

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var a = args!;
        switch (method!.Name)
        {
            case "get_Json": return State;
            case "Save":
                if (RejectSave) throw new PaperTodoPluginException("write", "Save failed");
                State = (string)a[0]!;
                break;
            case "List": return new PaperPluginRuntimePaper[] { new("view") };
            case "GetPaper": return new PaperSnapshot("view", "note", Title, true, false, false, "test");
            case "SetTitle": Title = (string)a[1]!; Renames++; break;
            case "SetCapsulePresentation": Capsule = ((PaperCapsulePresentation)a[1]!).PlainText; break;
            case "ListTodos": return Todos;
            case "Subscribe":
                if (a[0] is Action<PaperPluginRuntimeEvent> callback) Message = callback;
                return this;
            case "SetActionHandler": Click = (Action<PaperTodoActionInvocation>)a[0]!; break;
            case "SetActions": Actions[(string)a[0]!] = ((IReadOnlyList<PaperTodoAction>)a[2]!)[0].Id; break;
            case "Clear": Actions.Remove((string)a[0]!); break;
            case "PostToBody": return Body.OnRuntimeMessage((JsonElement)a[1]!);
            case "Post":
                Message(new(PaperPluginRuntimeEventKind.Message, "view", (JsonElement)a[0]!));
                return true;
            case "UpdateTodo":
                if (RejectUpdate) throw new PaperTodoPluginException("write", "Update failed");
                var request = (UpdateTodoRequest)a[0]!;
                Updates.Add(request);
                int i = Todos.FindIndex(t => t.PaperId == request.PaperId && t.Id == request.TodoId);
                Todos[i] = Todos[i] with { Done = true };
                break;
            case "Dispose": break;
            default: throw new NotSupportedException(method.Name);
        }
        return null;
    }

    [STAThread]
    public static void Main()
    {
        var api = Create<ITestHost, Host>();
        var host = (Host)api;
        var plugin = new InProgressPlugin();
        using var runtime = plugin.CreatePluginRuntime(new PaperPluginRuntimeContext
        {
            ProviderId = "test", ApiVersion = "2.2", UiLanguage = "en", Workspace = api,
            Papers = api, State = api, GrantedPermissions = new HashSet<string>(),
            GlobalTopBar = null!, GlobalShortcuts = null!, Settings = null!
        });
        var theme = new PaperBodyTheme(false, "#ffffff", "#202020", "#777777", "#335588",
            "#eeeeee", "Segoe UI", 1);
        using var body = host.Body = plugin.Create(new PaperBodyContext
        {
            ProviderId = "test", ApiVersion = "2.2", UiLanguage = "en", Workspace = api,
            Runtime = api, StateJson = "{}", StateVersion = 1, TargetStateVersion = 1,
            SaveStateJson = _ => throw new InvalidOperationException(),
            Paper = null!, Body = new PaperBodySurfaceContext
            {
                Theme = theme, Controls = null!, SetInputClaims = null!, MarkDirty = null!,
                OpenExternal = null!, RequestReload = null!
            }
        });
        var view = (ScrollViewer)body.View;
        var list = (StackPanel)view.Content;
        void Refresh() => api.Post(JsonSerializer.SerializeToElement(new { Action = "refresh", Key = "" }));
        static void Check(bool ok) { if (!ok) throw new InvalidOperationException("In Progress check failed"); }
        void Start(int i) => host.Click(new("start", host.Todos[i].PaperId, "1", host.Todos[i]));
        Grid Row(int i) => (Grid)list.Children[i];
        string Text(int i) => ((TextBlock)((StackPanel)Row(i).Children[1]).Children[0]).Text;
        static void Press(Grid row, int column) => ((Button)row.Children[column]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Refresh();
        Check(view.Background == Brushes.Transparent && host.Actions["b"] == "remove");
        Check(host.Title == "In Progress" && host.Capsule == "In Progress · 1");
        host.Title = "My list";
        Refresh();
        Check(host.Renames == 1 && host.Capsule == "My list · 1");
        var provider = (IPaperMiniViewProvider)body;
        ScrollViewer Mini() => (ScrollViewer)provider.CreateMiniView(new(270, 156, 230, 140, theme))!;
        var first = Mini();
        var mini = Mini();
        var preview = (StackPanel)mini.Content;
        Check(mini.Parent == null && !ReferenceEquals(first, mini) && !ReferenceEquals(preview, list));
        provider.OnMiniViewVisibilityChanged(true);
        Check(preview.Children.Count == 1 && mini.Background == Brushes.Transparent);
        host.RejectSave = true;
        Start(0);
        Check(list.Children[0] is Button && preview.Children[0] is Button);
        host.RejectSave = false;
        for (int i = 0; i < 100; i++) Start(0);
        Check(list.Children.Count == 2 && host.Actions["a"] == "remove");
        Check(host.Capsule == "My list · 2" && Row(0).Children.Count == 4);
        Check(((Button)Row(0).Children[2]).Opacity == 0);
        string[] Order() => JsonDocument.Parse(host.State).RootElement.GetProperty("keys").Deserialize<string[]>()!;
        var original = Order();
        void Move(string key, string? before) =>
            api.Post(JsonSerializer.SerializeToElement(new { Action = "move", Key = key, Before = before }));
        Move(original[1], original[0]);
        Check(Order().SequenceEqual(original.Reverse()) && host.Updates.Count == 0);
        Move(original[1], "gone");
        Check(Order().SequenceEqual(original.Reverse()));
        Move(original[1], null);
        Check(Order().SequenceEqual(original));
        host.Todos[0] = host.Todos[0] with { Text = "", LinkedPath = "D:/folder/report.pdf" };
        Refresh();
        Check(Text(1) == "report.pdf" && Text(0) == "Task");
        body.OnThemeChanged(theme with { IsDark = true, TextColor = "#eeeeee", FontScale = 1.6 });
        view.Measure(new Size(190, 300));
        view.Arrange(new Rect(0, 0, 190, 300));
        Check(view.FontSize == 13 * 1.6 && view.Background == Brushes.Transparent);
        Check(preview.Children.Count == 2 && mini.FontSize == view.FontSize);
        mini.Measure(new Size(190, 100));
        mini.Arrange(new Rect(0, 0, 190, 100));
        Press((Grid)preview.Children[0], 2);
        Check(host.Updates.Count == 0 && Text(0) == "report.pdf" && preview.Children.Count == 1);
        host.RejectUpdate = true;
        Press(Row(0), 0);
        host.RejectUpdate = false;
        Refresh();
        Check(Text(0) == "report.pdf");
        var window = new Window
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            Left = -20000, Top = -20000, Width = 300, Height = 200, Content = view
        };
        window.Show();
        window.UpdateLayout();
        var retiring = Row(0);
        Press((Grid)preview.Children[0], 0);
        if (SystemParameters.ClientAreaAnimation)
        {
            Check(!retiring.IsEnabled && ((TextBlock)((StackPanel)retiring.Children[1]).Children[0])
                .TextDecorations == TextDecorations.Strikethrough);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        Check(list.Children[0] is TextBlock);
        window.Close();
        provider.OnMiniViewVisibilityChanged(false);
        Check(preview.Children[0] is TextBlock);
        Check(host.Updates.Single() is { PaperId: "a", TodoId: "1", Done: true, Text: null });
        Start(1);
        host.Todos.RemoveAt(1);
        Refresh();
        Check(host.Actions.Count == 0 && list.Children[0] is TextBlock);
        Check(host.Capsule == "My list · 0");
        Console.WriteLine("PASS native In Progress migration, actions, failures, layout and completion");
    }
}
