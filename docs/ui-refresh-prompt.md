# Buoy 全局 UI 装修提示词（v1）

> 目标：把现有的白色界面从"能用的拼装风格"升级为一套**成体系的设计语言**——统一的色板、字阶、圆角、间距、控件状态与浮层质感，覆盖看板、边条胶囊、展开面板、编辑弹窗、便签全部界面。

## 一、候选 UI 库筛选结论

用户列出的 5 个候选全部是 **React / Web 生态**，Buoy 是 **.NET 10 WPF 桌面应用**（无边框分层窗口 + 自绘胶囊 + 泳道矩阵 + 拖拽换阶段 + 托盘常驻），它们**无法直接使用**：

| 候选 | 性质 | 结论 |
| --- | --- | --- |
| Ilinxa Kanban Board | React + shadcn | 不可用：技术栈不符，引入需整体重写为 Web |
| @oge-ui/react-kanban | React 商业授权 | 不可用：同上，且生产环境需付费 |
| ReUI / shadcn-kanban-board | shadcn 生态 | 不可用：同上 |
| dnd-kit | 无头拖拽原语 | 不可用：Web DOM 事件模型，WPF 无对应运行时 |

WPF 侧同类候选（WPF-UI、HandyControl、MaterialDesignInXaml、MahApps.Metro）评估：整套控件库会覆盖现有深度定制（无边框胶囊、泳道矩阵、自定义拖拽 Ghost、日期块选），且显著增加安装包体积与视觉冲突。**结论：不引库，自建 design tokens + 手写控件样式**——项目已有 `Themes/Light.xaml` 走这条路线，当前问题是 token 完整度不够、大量硬编码散落。

可借鉴的只是设计语言：shadcn 的中性灰阶 + 单一品牌色 + 4/8px 栅格 + 细边框层级 + 克制的阴影。

## 二、设计语言：Airy Fluent（清透浮标）

### 2.1 颜色 tokens（Light）

| Token | 值 | 用途 |
| --- | --- | --- |
| PageBrush | #F4F6FA | 窗口内页底（比面更冷一档） |
| SurfaceBrush | #FFFFFF | 卡片、胶囊、弹窗底 |
| SurfaceAltBrush | #F7F9FC | 输入框、次级面 |
| BorderBrush | #E4E9F1 | 控件与卡片边框 |
| HairlineBrush | #EEF2F7 | 列表分隔 |
| TextBrush | #17202B | 主文本 |
| SoftTextBrush | #3C4759 | 次级标题 |
| MutedBrush | #62708A | 辅助文本 |
| FaintTextBrush | #8B97AB | 弱文本 |
| HintTextBrush | #A3AEBF | 占位、说明 |
| AccentBrush | #2F6FEB | 品牌蓝（唯一强调色） |
| AccentHoverBrush | #2560D8 | 主按钮悬停 |
| AccentPressedBrush | #1E53BE | 主按钮按下 |
| AccentSoftBrush | #EAF1FD | 选中底、浅蓝徽章 |
| AccentLineBrush | #B9D0F7 | 选中描边、focus 外圈 |
| Danger #DC4C56 / Warning #B26B00 / Success #14855F / Overdue #C2620D | — | 语义色 |
| DangerSoft/WarningSoft/SuccessSoft | 8% 透明度 | 语义软底 |

规则：**全应用只有一个强调蓝**；语义色只出现在状态点、徽章、紧急条、危险按钮；其余一律中性灰阶。所有透明度变体必须 token 化（`#26D94550` 之类的散写全部替换为 `DangerSoftBrush`/`DangerLineBrush` 等）。

### 2.2 字号阶梯（WPF 允许半磅）

| 级别 | 字号 | 字重 | 用途 |
| --- | --- | --- | --- |
| Display | 20 | Bold | 看板标题、便签标题 |
| Title | 16 | SemiBold | 弹窗标题、面板标题 |
| Subtitle | 13.5 | SemiBold | 分组名、区块标题 |
| BodyStrong | 12.5 | SemiBold | 卡片标题、列表主行 |
| Body | 12 | Normal | 正文、输入 |
| Caption | 11 | Normal | 辅助行、统计 |
| Micro | 10 | Normal/SemiBold | 徽章、时间戳 |

不在阶梯内的字号（9.5、10.5、11.5 混用）一律归入相邻级别。

### 2.3 圆角阶梯

6 = chip/徽章；8 = 输入、按钮、图标按钮；10 = 卡片、单元格；12 = 泳道横幅、气泡；14 = 面板；16 = 弹窗；20 = 主窗口外壳与胶囊。

### 2.4 间距

4px 栅格：4 / 6 / 8 / 10 / 12 / 16 / 20 / 24。页面外边距 24；区块间距 12；控件内边距纵向 6–8。

### 2.5 层次与阴影

- 列表与卡片：**1px 边框 + 白底**，不用投影（分层窗口软件渲染，大面积 Blur/阴影会掉帧）。
- 仅浮层（边条面板、弹窗、便签、菜单）使用极轻投影：`DropShadowEffect` 半径 12、不透明度 0.10、方向 270、深度 2。
- 悬停反馈优先用边框色/底色变化，不做上浮位移。

### 2.6 控件状态

- 悬停 120ms 过渡（WPF 直接切色即可）；
- 焦点：边框变 AccentBrush，外加 2px AccentSoft 光晕；
- 按下：主按钮加深一档；幽灵按钮用 Divider 灰底；
- 禁用：整体 45% 透明，光标 Arrow。

### 2.7 图标

统一 Segoe MDL2 Assets 与几何 Path，字号 10–12，颜色随文本层级（默认 Muted，悬停 Accent 或 Text）。不再混用 emoji（✎ ✕ 等）与文字符号（▾），统一改为字形。

## 三、分界面改造清单

### 3.1 主看板（MainWindow.xaml）

1. 外壳：外层 20 圆角窗口加深一档边框（#DDE4EE）；内容区加 24 外边距不变。
2. 顶栏：所有图标按钮统一 30×30、圆角 8、悬停 Hover 底色；关闭按钮悬停红底白字；标题 20 Bold（看板名）；副标题 11 Muted；「未完成」统计改为一个小徽章。
3. Tab：保留胶囊式，但统一为 Caption 字号、内边距 12,6，选中蓝底浅+蓝字，悬停浅灰底。
4. 工具栏：快速添加输入 40 高白底、1px 边、focus 蓝边；「管理泳道」改次级按钮（白底 1px 边，悬停浅灰）；「?」按钮 30 圆。
5. 泳道表头：删除 2px 整条色带，改为 8px 色点 + Subtitle 名称 + 右侧计数徽章；表头区高度收紧。
6. 泳道横幅：背景改为泳道色 3.5% 透明度，边框同色 12%，圆角 14；左侧分组列加 3px 竖色条、名称 Subtitle、进度 3px；右侧单元格改为无边框浅底（#F7F9FC），圆角 10，悬停才出现 1px 浅边；拖拽目标用 1px 蓝虚线与 8% 蓝底。
7. 任务卡片：白底、1px #E6EBF3、圆角 10、内边距 10,9；标题 BodyStrong 两行截断；元信息 Micro 分级灰；底部进度 3px；悬停边框 AccentLine + 阴影极淡（可选）；完成态去饱和底。
8. 紧急条：DangerSoft 底、左侧 3px 红条（圆角）、圆角 10、高度 36；chip 白底红边。
9. 空状态：单元格内居中改为虚线圆角框（1px dashed #D7DEE9）+ 弱文案，不再只写"拖任务到这里"。
10. 全局滚动条：6px 细滚动条，圆角 thumb #C9D4E2、悬停 #AFBDD0，透明轨道、无箭头——替换默认 Win32 滚动条（这是"不成体系"最明显的一处）。

### 3.2 边条胶囊（EdgeBarWindow.xaml）

1. 胶囊：仍为白色高不透明底，1px 边 #E4E9F1，圆角 20，内部统一 8px 内边距。
2. 统计按钮：圆角 9、悬停 Hover；数字 13.5 SemiBold、标签 10.5 Muted。
3. 「+」主按钮：34×34、圆角 12、品牌蓝渐变（#4C86F2 → #2F6FEB）、悬停加深、按下缩放 0.96（已有动画保留）。
4. 图钉/便签/铅笔图标按钮：统一 28×28 圆角 8，悬停浅灰底；图钉固定态沿用浅蓝底+蓝描边。
5. 竖条：图标纵向间距 6，同一套 hover 语义。

### 3.3 展开面板（EdgePanelView.xaml / BarPopoverView.xaml）

1. 面板底：白 98%、圆角 14、1px 边、轻投影。
2. 头部：标题 Title、右侧图标按钮 28 圆角 8。
3. 列表项：高 40、圆角 8、悬停 #F4F7FB；分隔发丝线。
4. 底部操作：次级按钮 + 主按钮右对齐。

### 3.4 编辑弹窗（TaskEditorWindow 等）

1. 弹窗：白底、圆角 16、1px 边、轻投影；无系统标题栏（现状保持）。
2. 头部：标题 Title 16 SemiBold + 副标题 Caption Muted；关闭按钮 30 圆。
3. 表单：字段标签 Caption Muted、输入 36 高圆角 8；分组标题 Subtitle + 12 间距。
4. 底栏：右对齐「取消」幽灵 + 「保存」主蓝；非法表单主按钮禁用（45% 透明）。
5. 所有弹窗统一同样式，删除各自散写色值。

### 3.5 便签（StickyNoteWindow.xaml）

1. 白底圆角 12、1px 边、轻投影；顶部 4px 标签色条。
2. 标题 BodyStrong；工具按钮 24 圆角 6 悬停浅灰。
3. 保持贴桌面、拖动、置顶行为不变。

## 四、验收标准

- `dotnet build -c Release` 0 警告 0 错误；测试 43/43 通过。
- 实机截图：看板、边条胶囊、展开面板、任务编辑弹窗各一张，字号/圆角/边色符合本文档。
- 全部滚动区域为细滚动条，无默认 Win32 外观。
- 除图表/标签色等业务数据色外，XAML 中不再新增散写颜色；语义透明度统一走 token。
- 交互与数据行为零变化：拖拽、点击、持久化、自动保存、置顶均保持原逻辑。
