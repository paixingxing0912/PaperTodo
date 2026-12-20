using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using PaperTodo.Plugin;

namespace PaperTodo.InProgress;

public sealed class InProgressPlugin : IPaperBodyPlugin, IPaperPluginRuntimeProvider
{
    public IPaperBodySession Create(PaperBodyContext context) => new ProgressBody(context);
    public IPaperPluginRuntime CreatePluginRuntime(PaperPluginRuntimeContext context) => new ProgressRuntime(context);
}

internal record Labels(string Start, string Remove, string AddHint, string RemoveHint,
    string Done, string Empty, string Retry, string Untitled, string Title, string Drag)
{
    public static Labels For(string language) => language.Split('-')[0] switch
    {
        "zh" => new("推进", "移出", "加入正在推进", "从正在推进移出", "完成原待办",
            "点击待办旁的「推进」加入这里", "操作失败，点击刷新", "未命名待办", "正在推进", "拖动排序"),
        "ja" => new("開始", "外す", "進行中に追加", "進行中から外す", "元のタスクを完了",
            "タスク横の「開始」で追加できます。", "失敗しました。クリックして更新", "無題のタスク", "進行中", "ドラッグして並べ替え"),
        "ko" => new("시작", "제외", "진행 중에 추가", "진행 중에서 제외", "원래 할 일 완료",
            "할 일 옆의 시작을 눌러 추가하세요.", "실패했습니다. 눌러서 새로 고침하세요.", "제목 없는 할 일", "진행 중", "드래그하여 순서 변경"),
        _ => new("Start", "Remove", "Add to In Progress", "Remove from In Progress", "Complete original task",
            "Click Start next to a task to add it here.", "Action failed. Click to refresh.", "Untitled task", "In Progress", "Drag to reorder")
    };
}

internal record Row(string Key, string Title, string Source);
internal record Command(string Action, string Key = "", string? Before = null);
internal record Snapshot(Row[] Rows, bool Failed = false, string? Completed = null);

internal sealed class ProgressRuntime : IPaperPluginRuntime
{
    private readonly PaperPluginRuntimeContext host;
    private readonly Labels labels;
    private readonly Dictionary<(string Paper, string Todo), bool> published = new();
    private readonly IDisposable papers, changes;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    private List<string> keys;
    private string? namedPaper;
    private (string Id, string Text)? capsule;
    private bool disposed;

    // Keep the original JS key format, including the order of the selected tasks.
    private static string Key(string paper, string todo) => JsonSerializer.Serialize(new[] { paper, todo },
        KeyOptions);
    private static readonly JsonSerializerOptions KeyOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public ProgressRuntime(PaperPluginRuntimeContext context)
    {
        host = context;
        labels = Labels.For(context.UiLanguage);
        using var state = JsonDocument.Parse(host.State.Json);
        keys = state.RootElement.TryGetProperty("keys", out var saved)
            ? saved.Deserialize<List<string>>() ?? [] : [];
        namedPaper = state.RootElement.TryGetProperty("namedPaper", out var id) ? id.GetString() : null;
        timer.Interval = TimeSpan.FromMilliseconds(80);
        timer.Tick += Tick;
        host.TodoActions.SetActionHandler(action =>
            Refresh(new Command(action.ActionId == "remove-menu" ? "remove" : action.ActionId,
                Key(action.PaperId, action.TodoId))));
        papers = host.Papers.Subscribe(e =>
        {
            if (e.Kind == PaperPluginRuntimeEventKind.Message && e.Message is { } message)
                Refresh(message.Deserialize<Command>());
            else Schedule();
        });
        changes = host.Workspace.Subscribe(new PaperTodoEventFilter
        {
            Kinds = new HashSet<PaperTodoEventKind>
            {
                PaperTodoEventKind.TodoCreated, PaperTodoEventKind.TodoChanged, PaperTodoEventKind.TodoDeleted,
                PaperTodoEventKind.PaperChanged, PaperTodoEventKind.PaperDeleted
            }
        }, _ => Schedule());
        Schedule();
    }

    private void Schedule()
    {
        if (!disposed && !timer.IsEnabled) timer.Start();
    }

    private void Tick(object? sender, EventArgs args)
    {
        timer.Stop();
        Refresh(null);
    }

    private void Refresh(Command? command)
    {
        if (disposed) return;
        try
        {
            var open = host.Workspace.ListTodos(includeBlank: false)
                .Where(t => !t.Done).ToDictionary(t => Key(t.PaperId, t.Id));
            var next = keys.Where(open.ContainsKey).Distinct().ToList();
            string? completed = null;
            if (command is { Action: "start" } && open.ContainsKey(command.Key) && !next.Contains(command.Key))
                next.Add(command.Key);
            if (command is { Action: "remove" }) next.Remove(command.Key);
            if (command is { Action: "move" } && command.Key != command.Before &&
                (command.Before == null || next.Contains(command.Before)) && next.Remove(command.Key))
                next.Insert(command.Before == null ? next.Count : next.IndexOf(command.Before), command.Key);
            if (command is { Action: "done" } && next.Remove(command.Key))
            {
                var todo = open[command.Key];
                host.Workspace.UpdateTodo(new UpdateTodoRequest
                {
                    PaperId = todo.PaperId, TodoId = todo.Id, Done = true
                });
                open.Remove(command.Key);
                completed = command.Key;
            }
            var paper = host.Papers.List().FirstOrDefault();
            var current = paper == null ? null : host.Workspace.GetPaper(paper.PaperId);
            var firstVisit = current != null && namedPaper != current.Id;
            if (firstVisit && current != null && System.Text.RegularExpressions.Regex.IsMatch(
                current.Title, @"^(笔记|Note|メモ|메모)[1-9][0-9]*$"))
            {
                host.Papers.SetTitle(current.Id, labels.Title);
                current = host.Workspace.GetPaper(current.Id);
            }
            if (firstVisit || !keys.SequenceEqual(next))
            {
                var id = current?.Id ?? namedPaper;
                host.State.Save(JsonSerializer.Serialize(new { keys = next, namedPaper = id }));
                namedPaper = id;
                keys = next;
            }
            if (current != null) UpdateCapsule(current);
            SyncActions(open);
            Publish(new Snapshot(keys.Select(k =>
            {
                var todo = open[k];
                var title = todo.Text.Trim();
                if (title.Length == 0) title = Path.GetFileName(todo.LinkedPath?.TrimEnd('/', '\\')) ?? "";
                return new Row(k, title.Length == 0 ? labels.Untitled : title, todo.PaperTitle);
            }).ToArray(), Completed: completed));
        }
        catch (PaperTodoPluginException)
        {
            if (!disposed) Publish(new Snapshot([], true));
        }
    }

    private void UpdateCapsule(PaperSnapshot paper)
    {
        var text = $"{paper.Title} · {keys.Count}";
        if (capsule == (paper.Id, text)) return;
        host.Papers.SetCapsulePresentation(paper.Id, new PaperCapsulePresentation
        {
            PreferredWidth = PaperCapsulePresentation.AutomaticWidth,
            PlainText = text,
            ToolTip = text,
            Components = [new PaperCapsuleComponent { Kind = PaperCapsuleComponentKind.Text, Text = text }]
        });
        capsule = (paper.Id, text);
    }

    private void Publish(Snapshot snapshot)
    {
        foreach (var paper in host.Papers.List())
            host.Papers.PostToBody(paper.PaperId, JsonSerializer.SerializeToElement(snapshot));
    }

    private void SyncActions(Dictionary<string, TodoSnapshot> open)
    {
        var selected = keys.ToHashSet();
        foreach (var id in published.Keys.ToArray())
        {
            if (open.ContainsKey(Key(id.Paper, id.Todo))) continue;
            host.TodoActions.Clear(id.Paper, id.Todo);
            published.Remove(id);
        }
        foreach (var (key, todo) in open)
        {
            var id = (todo.PaperId, todo.Id);
            var active = selected.Contains(key);
            if (published.TryGetValue(id, out var current) && current == active) continue;
            var action = new PaperTodoAction
            {
                Id = active ? "remove" : "start",
                Text = active ? "−" : labels.Start,
                ToolTip = active ? labels.RemoveHint : labels.AddHint,
                Icon = active ? PaperTopBarIcon.SvgPath("M3,1 H13 V15 L8,11 3,15 Z")
                    : PaperTopBarIcon.SvgPath("M3,3 L8,8 3,13 M9,3 L14,8 9,13", PaperTopBarSvgRenderMode.Stroke)
            };
            host.TodoActions.SetActions(todo.PaperId, todo.Id, active
                ? [action with { Placement = PaperTodoActionPlacement.Inline },
                   action with { Id = "remove-menu", Text = labels.Remove, Placement = PaperTodoActionPlacement.ContextMenu }]
                : [action]);
            published[id] = active;
        }
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        timer.Tick -= Tick;
        changes.Dispose();
        papers.Dispose();
    }
}
