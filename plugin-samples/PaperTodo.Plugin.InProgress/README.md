# 正在推进 / In Progress

将[成品目录](../../plugins/sample.in-progress.web/)复制到 PaperTodo 程序旁的 `plugins/` 下，重启并启用插件。新建空白笔记纸，在右键菜单的「正文类型」中选择「正在推进」。

- 在待办旁点「推进」加入列表，点实心书签旁的减号移出。折叠或隐藏汇总纸后仍可操作。
- 在完整纸片上拖动 ≡ 调整推进顺序。胶囊显示标题和任务数。
- 在汇总纸或悬停预览里，移到任务行后点减号只移出该项，勾选则完成原待办。
- 正文使用透明的 WPF 控件，由 PaperTodo 绘制纸面。可以直接启动原版程序。

为保留已绑定的纸片和选择，原生版沿用旧 ID `sample.in-progress.web` 和原来的工作区状态格式。升级时请先退出程序，备份旧插件目录并替换为成品，保留 `plugins/data` 和各工作区的插件数据。

在仓库根目录运行以下命令验证并打包。

```powershell
dotnet run --project tests/InProgressChecks/InProgressChecks.csproj -c Release
.\plugin-samples\Build-And-Install-NativePlugin.ps1 -ProjectPath .\plugin-samples\PaperTodo.Plugin.InProgress\PaperTodo.Plugin.InProgress.csproj
```
