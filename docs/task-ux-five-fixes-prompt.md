# 五项交互修正 开发提示词

> 交付目标：① 删除任务改为主题化确认框并写明后果；② 看板每个泳道独立纵向滚动，鼠标在哪条泳道滚轮就滚哪条，且「＋ 添加任务」固定在单元格底部始终可见；③ 任务详情富文本工具栏新增字号选择；④ 任务详情工具栏固定在左栏顶部，内容怎么滚都不消失；⑤「任务进展」从任务详情里的锚点段升级为独立非模态窗口。
>
> 铁律：只做这五项及其直接根因；不改数据库结构、不改仓储/ViewModel 数据语义、不改富文本保存格式、不改看板拖拽与卡片交互、不改其他窗口与设置项。

## 1. 问题与根因

| # | 现象 | 根因 |
|---|------|------|
| 1 | 任务卡片删除点一次变成「确认删除」，再点才删，全程没有说明 | `TaskEditorWindow.Delete_Click` 用 `_deleteArmed + 2.6s 计时器`做两击确认，只换按钮文字；应用其余删除均用主题化 `ConfirmDialog.Ask` |
| 2 | 泳道任务一多，整个看板一起滚，其他泳道被顶走；「添加任务」被卡片推到底部之外 | 卡片区没有自己的 `ScrollViewer`，单元格高度随内容无限增长，由外层 `LaneScroll` 统一滚动；`CellQuickAddBox` 在单元格第 1 行，随单元格一起滚出视口 |
| 3 | 富文本工具栏没有字号入口 | 工具栏只有撤销/重做、粗斜下划线、删除线、列表、颜色、高亮、表格、附件、清除格式 |
| 4 | 描述区/附件变长或外层滚动时，工具栏被滚出视野 | 工具栏是 `DescSection` 卡片第 0 行，整个 `DescSection`（含工具栏）都在 `ContentScroll` 里 |
| 5 | 「任务描述 / 任务进展」只是同一 `ScrollViewer` 里的锚点跳转，进展和描述挤在一个窗口 | `DescTab_Click/ProgressTab_Click` 调 `ScrollToSection`；`ProgressSection` 与 `DescSection` 同在一个 `StackPanel` 内 |

## 2. 方案与设计取舍

### 2.1 删除任务：单击打开主题化确认框

- 点底部「删除任务」→ `ConfirmDialog.Ask(this, "删除任务", $"删除「{title}」？\n\n任务描述、附件链接与进展记录会一并删除，且无法恢复。", "删除任务", danger: true)`。
- 确认后 `Deleted = true; Close();`，沿用 `MainWindow.OpenEditor/OpenNewTaskEditor` 的 `Closed` 回调 `_viewModel.DeleteTask(...)`，删除链路与流程记录清理不变。
- 移除 `_deleteArmed`、`_deleteTimer`、`DisarmDelete` 与「确认删除」文案切换，避免两重确认。
- 新建模式未落库前 `DeleteButton` 仍隐藏；落库后恢复正常。

### 2.2 看板泳道：单元格独立滚动 + 底部添加按钮固定

- `StretchStackPanel` 新增依赖属性 `ViewportHeight`（绑定外层 `LaneScroll.ViewportHeight`，`AffectsMeasure`）：
  - `ViewportHeight > 0` 时：`rowHeight = max(MinItemHeight, ViewportHeight / 子项数)`；每个子项按 `rowHeight` 约束测量并等高排列，面板期望高度 = `rowHeight × 子项数`。
  - 行数少：每条分组铺满视口高度（保留原「泳道铺满看板」观感）；行数多导致 `MinItemHeight × 行数 > 视口`：按最小行高排列，外层 `LaneScroll` 继续滚动。
  - `ViewportHeight <= 0` 时保留原自适应逻辑兜底。
- `LaneMatrix` 的 `StretchStackPanel.MinItemHeight` 由 `152` 调整为 `190`，保证最小行高下也能完整显示一张卡片（≥112）+ 底部添加按钮。
- 单元格模板（`MainWindow.xaml`）：
  - 第 0 行改为固定高度的 `Grid`：卡片 `ItemsControl` 放进 `ScrollViewer`（`VerticalScrollBarVisibility="Auto"`、`HorizontalScrollBarVisibility="Disabled"`、`Visibility` 绑 `HasTasks`），空态占位仍叠放在同一格里；无任务时不出现滚动条。
  - 第 1 行 `CellQuickAddBox` 保持不动，天然固定在单元格底部；任务再多也不随卡片滚动。
- 滚轮语义：WPF 鼠标滚轮按指针所在元素路由，指针在哪个单元格的 `ScrollViewer` 上就滚哪个泳道的任务列表；列表滚到边界或无溢出时自然冒泡给外层 `LaneScroll`。
- 不改：卡片模板、拖拽换列/卡片拖拽预览、进度条拖动、完成/归档按钮、空态文案、表头重排与边条固定、紧急任务横条、顶部快速添加。

### 2.3 富文字号

- 工具栏在 B/I/U/S 之后加入 `ComboBox x:Name="FontSizeBox"`（宽 68、高 27，`BasedOn SoftCombo`，`AutomationProperties.Name="字体大小"`，`ToolTip="字体大小"`），选项：`10 / 11 / 12 / 12.5 / 14 / 16 / 18 / 20 / 24 / 28`。
- 选择字号：对 `DetailBox.Selection` 执行 `ApplyPropertyValue(TextElement.FontSizeProperty, size)`；无选区时作用于后续输入光标；随后 `DetailBox.Focus()` 回到正文。
- 光标/选区移动时用 `Selection.GetPropertyValue(TextElement.FontSizeProperty)` 反向同步下拉显示；混合字号不选中任何项。
- `ClearFormat_Click` 同时把字号恢复为默认 `12.5`。
- 数据格式：字号随 `XamlPackage` 自然保存与加载，不改 `RichTextDocument`、不改 `buoy:xaml:` 前缀、旧富文本原样打开。

### 2.4 工具栏置顶

- 左栏 Grid 只保留两行：第 0 行 `Auto` 固定工具栏（`SubtleFillBrush` 底 + 1px 边框 + 顶部圆角），第 1 行 `*` 为 `ContentScroll`。
- `ContentScroll` 内只放描述卡片主体：附件条、`RichTextBox DetailBox` 及其覆盖层（表格操作条/颜色与表格浮层/拖入文件提示）、字数底栏；外层卡片用左右下边框 + 底部圆角。
- 工具栏不再出现在滚动内容里，滚动描述/附件/缩小窗口时始终可见。RichTextBox 原有固定高度、内部滚动、表格列宽同步、拖拽文件、字数统计、自动保存全部保持不变。

### 2.5 「任务进展」独立窗口

- 新建 `Windows/TaskProgressWindow.xaml(.cs)`：
  - 非模态 `Show()`，`Owner = MainWindow`（若可见），`WindowStartupLocation=CenterOwner`，可缩放、无边框圆角与现有窗口一致；默认约 560×700，最小 460×420。
  - 头部：图标 + 「任务进展」+ 任务标题（截断 + ToolTip）+ 关闭 ✕；可拖动头部；Esc 关闭。
  - 输入条固定在头部下方（头像「我」+ 输入框 `ProgressInput` + 记录按钮，空输入禁用，Enter 发送）。
  - 时间线在 `ScrollViewer` 内，沿用现有进展/系统变更模板：用户进展白色气泡、泳道/分组/进度变更 `旧 → 新`、说明与时间、按天分组；数据仍走 `_viewModel.GetTaskLogs` / `_viewModel.AddTaskLog(taskId, text, TaskLogKind.Comment)`。
  - 订阅 `_viewModel.TasksReloaded`：任务仍在则刷新标题与时间线（编辑器里换泳道/改进度立刻可见）；任务已删除（`FindTask` 返回 null）则自动关闭；`Closed` 时退订。
- 任务详情窗口（`TaskEditorWindow`）：
  - 删除「任务描述 / 任务进展」Tab 行、`EditorTab` 样式、`DescTab_Click`、`ProgressTab_Click`、`ScrollToSection`、`ProgressSection` 整段与对应事件处理方法；详情窗只保留任务描述 + 信息栏。
  - 在头部右侧、关闭 ✕ 左边放一个入口按钮 `ProgressButton`（`ChipButton` 风格）：图标 `E81C` + 「任务进展」+ 数量 `ProgressCountText`，`ToolTip="在独立窗口查看并记录任务进展"`，`AutomationProperties.Name="任务进展"`。
  - 点击：新建模式先 `EnsureCreated()`（主题为空则原样提示「请先填写任务主题」，不落库）；随后触发 `ProgressRequested` 事件，由 `MainWindow` 统一打开/唤醒该任务的进展窗口。
  - `RefreshLogs()` 改为只刷新入口数量；`Activated` 时刷新一次数量（从进展窗口记完返回时数字即时更新）。
- `MainWindow`：
  - 新增 `Dictionary<string, TaskProgressWindow> _openProgressWindows`；`OpenProgressWindow(task)` 同一任务复用实例并 `BringToFront`，`Closed` 时移除。
  - `OpenEditor` / `OpenNewTaskEditor` 订阅 `editor.ProgressRequested`；新建任务落库后 `CreatedTask` 可用。

## 3. 改动文件

1. `src/Buoy.App/Controls/StretchStackPanel.cs`
2. `src/Buoy.App/Windows/MainWindow.xaml`、`MainWindow.xaml.cs`
3. `src/Buoy.App/Windows/TaskEditorWindow.xaml`、`TaskEditorWindow.xaml.cs`
4. `src/Buoy.App/Windows/TaskProgressWindow.xaml`、`TaskProgressWindow.xaml.cs`（新增）
5. `tests/Buoy.App.Tests/StretchStackPanelTests.cs`（新增，验证视口约束行高/外层滚动兜底）

## 4. 不做什么

- 不改数据库表、列、索引、仓储、迁移与插件接口。
- 不改任务日志文本格式、`TaskLogViewModel` 解析、主界面「记录」Tab 的汇总与筛选。
- 不改富文本保存格式、`RichTextDocument` 逻辑、表格/颜色/高亮/附件功能。
- 不改看板表头拖拽、卡片拖拽与列预览、进度拖动、紧急条、归档、边条/胶囊。
- 不改任务详情自动保存、Esc 关闭、失焦提交、表单校验、卡片颜色、人员选择。
- 不新增设置项与配置开关。

## 5. 验收标准

1. 任务详情点「删除任务」立即弹出主题化确认框，正文含任务标题与不可恢复说明；取消不删，确认后任务从看板移除。
2. 单分组且某泳道任务很多时：该列出现自己的纵向滚动条，鼠标悬停该列滚轮只滚该列卡区；每列「＋ 添加任务」始终贴在列底可见；卡片拖拽换列、进度拖动正常。
3. 多分组时行数铺满视口；分组数量多到超过视口时外层 `LaneScroll` 仍能滚动。
4. 富文本选中文字后选字号立即生效；光标移入不同字号文本下拉同步；「清除格式」后回到 12.5；保存关闭再打开字号保留，旧任务富文本正常显示。
5. 描述区滚动、附件条展开、窗口缩到最小时，富文本工具栏仍固定可见；表格浮条、颜色/表格/附件弹层位置正常。
6. 任务详情头部显示「任务进展 N」按钮；点击打开独立非模态窗口；窗口内可记录进展并出现在时间线顶部；同一任务再次点击复用同一窗口；编辑器改泳道/进度后进展窗口时间线刷新；任务删除后进展窗口自动关闭。
7. Release 构建 0 警告 0 错误；全部测试通过；实机 UI 截图确认无回归。
