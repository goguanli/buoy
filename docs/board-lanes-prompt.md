# 看板泳道：参考 Kanri 的列底部添加与泳道颜色 开发提示词

> 交付目标：① 每条泳道（看板列）底部常驻「+ 添加任务」，就地展开输入框，回车把任务加到该泳道；② 泳道颜色从"一个 6px 圆点"升级为整列可感知的配色（表头色带 + 单元格浅色底），颜色继续在「管理泳道」里选，选完看板立刻生效；③ 保留 Buoy 自己的矩阵（分组×泳道）、卡片和白色主题语言，不照搬 Kanri。

## 1. 调研：Kanri 的列设计

查了 Kanri（Tauri + Nuxt，离线看板）的 `components/kanban/Column.vue` 与类型定义：

- **列 = 圆角面板**：`bg-elevation-1 rounded-lg p-2`，表头是「粗体列名 + 数量胶囊 + ⋯ 菜单」。
- **底部常驻添加条**：卡片列表下方固定一条 `+ Add Card`，底色素、文字弱化、整条可点、hover 变色。
- **点击后就地展开**：同一位置变成输入区（textarea + 添加/取消按钮），回车提交；提交后收起，滚到新卡片。⋯ 菜单还能「加到列首」。
- **列本身没有颜色字段**：`Column { id, title, cards }`，颜色属于卡片/标签/主题。所以「每条泳道自定义颜色」是 Buoy 自己的扩展，不是复制 Kanri。

**借鉴**：底部常驻添加条、点击就地展开、回车提交、提交后收起。
**不借鉴**：Kanri 的列色方案（不存在）；textarea 多行大输入（Buoy 任务标题短）；⋯ 菜单（Buoy 已有「管理泳道」）。

## 2. 现状与差距

- `Stage`（即看板列/泳道）**已有 `Color` 字段与 8 色 `StagePalette`**，`stages.color` 已落库；`StageManagerWindow` 已有选色圆点；表头已有 6px 色点。
- 但颜色只体现为小圆点，整列看不出身份；用户感知不到"可自定义"。
- 列内没有添加入口；顶部 `BoardQuickAdd` 只能加到「第一条泳道 + 第一个分组」。
- `BoardViewModel.AddTask` 不接收泳道参数，固定取首个 Stage/Lane。
- 数据层不需要新表/迁移：颜色已有列，保存走现有 `SaveStages`。

## 3. 产品决定

### 3.1 泳道颜色（复用现有数据，强化呈现）

- 颜色仍来自 `stages.color`，仍用现有 8 色板，选色入口仍是「管理泳道」。
- **表头**：整条表头铺 4~5% 泳道色浅底，底部 2px 泳道色（约 35% 不透明度）作为列色带；名称不变，色点从 6px 调为 8px。
- **单元格**：背景由中性灰改为泳道色 3% 浅底，1px 边框用泳道色约 9%；拖拽高亮样式保持现状（蓝色高亮覆盖）。
- 颜色只做"身份提示"，不抢卡片内容；完成列若用绿色，卡片仍保持白色。

### 3.2 列底部添加（按 分组×泳道 就地添加）

- 每个单元格底部常驻一条 `+ 添加任务`（弱化文字、整条可点，hover 铺泳道色浅底）。
- 点击后就地变为单行输入框，占位「输入标题，回车添加」；下方小字「回车添加 · Esc 取消」。
- 回车：标题非空则调用带 `laneId + stageId` 的 `AddTask`，默认「普通」优先级；提交后收起（刷新后自然复位）。
- Esc 或失焦：收起，不产生任务。
- 顶部 `BoardQuickAdd` 保持不变（仍加到首条泳道，占位文案不动）。
- 多分组时每个格子都有自己的添加条，任务落到该分组+该泳道，语义明确；单分组时视觉上就是"列底部按钮"。

### 3.3 不做

- 不做列头内联改名/改色弹层（改名改色仍在「管理泳道」）。
- 不做 Kanri 式 ⋯ 菜单、不加"加到列首"。
- 不改矩阵结构、不改边条/胶囊、不改卡片模板。

## 4. 改造点

1. `StageHeaderViewModel`：新增 `HeaderTintBrush`（色 0x0D）、`HeaderLineBrush`（色 0x59）。
2. `StageCellViewModel`：构造时传入 `stageColor`，新增 `CellTintBrush`（0x08）、`CellBorderBrush`（0x18）。
3. `BoardViewModel.Reload`：把 `stage.Color` 传进单元格 VM。
4. `BoardViewModel.AddTask`：签名加可选 `long? stageId = null, long? laneId = null`，缺省回退首条，保证旧调用不变。
5. 新控件 `Controls/CellQuickAddBox.xaml(.cs)`：折叠态按钮 / 展开态输入框 + 提示，回车提交、Esc/失焦收起，暴露 `AddRequested(string title)`。
6. `MainWindow.xaml`：表头铺色带；单元格换浅底+浅边框；单元格结构改为「卡片区 + 底部添加条」。
7. `MainWindow.xaml.cs`：`CellQuickAdd_AddRequested` 从 `DataContext` 取 `LaneId/StageId` 调 `AddTask`。
8. 设计稿 `design/board-lanes.html`：4 列不同颜色、底部添加交互、泳道设置抽屉改色实时生效。

## 5. 验收

- 看板 4 条泳道颜色肉眼可分辨，颜色与「管理泳道」一致；改色后返回看板立即变化。
- 每列底部可见「+ 添加任务」；点击展开输入，回车后任务出现在该列（正确分组/泳道），Esc 不产生任务。
- 拖拽换列、卡片详情、顶部快速添加、边条均无回归。
- Debug/Release 构建 0 错误，现有测试全过；实机截图验收白底无色差。
