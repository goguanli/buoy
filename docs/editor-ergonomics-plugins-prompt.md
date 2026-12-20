# 详情窗口人体工学 + 去置顶 + 插件入口与管理界面 开发提示词

> 交付目标：① 任务详情窗口的布局与大小按真实使用方式重新设计（可调大小、记忆位置、左右分区各司其职）；② 所有应用内弹窗取消强制置顶，不再压住用户正在操作的其他软件；③ 插件入口升级为应用内统一风格的浮层，并在设置页提供完整的插件管理界面（列表/启停/打开/目录/重扫描）。

---

## 1. 现状问题

### 1.1 任务详情窗口（人体工学）
- **固定 960×720、不可调整**：小屏（768 高）装不下，大屏浪费；每次打开位置都变。
- **单栏布局把富文本详情挤到底部**：字段堆叠后详情区只剩 ~180px 可见，写内容必须先滚动——最常用的区域可见性最差；左侧宽 900px 只放 300px 宽的内容，横向浪费。
- 无 WindowChrome：即使改成可调整大小，无边框窗口也需要自绘缩放边。
- 窗口尺寸/位置不持久化。

### 1.2 强制置顶
- `TaskEditorWindow Topmost="True"`：编辑任务时窗口永远压在浏览器/IDE 之上，用户无法边查资料边写任务——报告为「使用非常不友好」。
- 同样问题存在于 StageManager / CabinetEditor / ItemEditor / PersonEditor / StageReason 五个弹窗。便签（桌面贴纸）保持浮窗是产品语义，不动。

### 1.3 插件
- 边条 ⧉ 用原生 `ContextMenu`：无图标、无描述、风格与应用脱节；
- 没有任何管理界面：看不到装了哪些插件（版本/描述），不能停用/启用，不能从主窗口打开插件，没有打开插件目录、重新扫描的入口；
- `PluginManifest` 缺 `version/description` 字段。

---

## 2. 产品决定（按此实现）

### 2.1 任务详情窗口 = 左右分区 + 可调 + 记忆

- **布局**（自上而下）：
  1. 标题行（任务详情 · 分组·泳道 · ✕）+ 分隔线（现状保留）；
  2. **标题大输入框**：通栏；
  3. **优先级胶囊 + 分组/泳道下拉**：同一行通栏（现状保留）；
  4. **主体两栏**：左栏固定 340px（可滚动）放全部元数据字段——标签、变更说明（条件显示）、时间与人员（开始/结束一行、负责人/参与人各自整行）、任务进展（紧凑滑杆+档位，沿用上一版设计）；右栏 `*` 放**富文本详情 + 活动记录浮层**，占满剩余高度（删除 MinHeight=180 塌陷补丁）；
  5. 底栏（删除任务 · 自动保存提示 · 关闭）现状保留。
- **可调整大小**：`ResizeMode=CanResize` + `WindowChrome`（CaptionHeight=0、ResizeBorderThickness=6、GlassFrameThickness=0），边缘可拖拽缩放；MinWidth 820、MinHeight 560。
- **尺寸与位置记忆**：首次打开按工作区自适应（宽 = min(1060, 工作区宽−72)，高 = min(740, 工作区高−96)，居中）；之后读写 settings `editor.bounds`（`x,y,w,h`），打开前 clamp 到工作区；关闭时保存。settings 读写经 BoardViewModel 暴露的 `GetSetting/SetSetting`。
- 分区各自滚动，活动记录浮层照旧覆盖右栏。

### 2.2 去置顶

- 移除 6 个应用内弹窗的 `Topmost="True"`：TaskEditor / StageManager / CabinetEditor / ItemEditor / PersonEditor / StageReason。Owned 窗口仍会保持在主窗口之上，但不再压住其他应用。
- 「失焦自动保存」保留（Deactivated 提交），用户切走不丢数据。
- 边条（Topmost=True，随鼠标显隐）与桌面便签浮窗语义不变。

### 2.3 插件入口与管理界面

- **清单扩展**：`PluginManifest` 增加 `version`、`description`（可缺省，空串兜底）。
- **停用机制**：settings `plugins.disabled`（逗号分隔 id）；`PluginHost.BarItems` 过滤停用项；新增 `ManagedItems`（全部条目 + Enabled 状态）供管理界面；`Load()` 改为可重复调用（先清空再扫描）。
- **边条入口**：⧉ 改为统一风格浮层（Popup）：头部「插件」，行 = 图标(或字形) + 名称，点击打开插件；底部「管理插件 ›」→ 打开主窗口设置页（新增 `SettingsRequested` 事件，AppController 转到 ShowPanel + 设置页签）。浮层按边条朝向弹出（右贴边→左侧、左贴边→右侧、横条→上/下）。
- **管理界面（设置页新增「插件」卡片）**：
  - 行 = 图标 + 名称 + 版本/描述（灰字）+ 启用 Toggle + 「打开」按钮；
  - 卡片底部操作：「打开插件目录」（explorer 打开 `%APPDATA%\Buoy\plugins`）、「重新扫描」；
  - Toggle 切换 → settings 更新 → 边条浮层即时生效（BoardViewModel 触发 `PluginsChanged`，AppController 重发 SetPlugins）；
  - 空态：说明插件目录位置与 plugin.json 结构。
- **打开插件**：设置页「打开」与浮层共用 `OpenPluginRequested` 事件 → AppController → `_plugins.Open(id)`。

---

## 3. 不做什么

- 不做插件市场/下载/签名校验（手动放目录的定位不变）；
- 不做插件进程托管策略调整（KeepAlive 语义不变）；
- 不给编辑窗口加最大化按钮；
- 不改边条/便签的浮窗行为。

## 4. 涉及文件

| 模块 | 文件 |
| --- | --- |
| 详情窗口 | `TaskEditorWindow.xaml(.cs)`（双栏/WindowChrome/bounds）、`BoardViewModel`（GetSetting/SetSetting） |
| 去置顶 | 上述 6 个弹窗 XAML |
| 插件 | `PluginManifest.cs`（+version/description）、`PluginHost.cs`（停用过滤/ManagedItems/可重复 Load）、`EdgeBarWindow.xaml(.cs)`（浮层）、`MainWindow.xaml(.cs)`（设置页插件卡 + 事件）、`BoardViewModel`（Plugins 集合 + settings）、`AppController`（接线） |

## 5. 验收标准

1. 详情窗口边缘可拖拽缩放（820×560 下限），关闭后重开尺寸与位置保持；首次打开自适应屏幕且居中。
2. 详情窗口为「标题/优先级通栏 + 左 340 元数据栏 + 右侧富文本占满」，右栏无塌陷；左栏可滚动。
3. 任务详情及全部 5 个弹窗不再置顶：编辑时可切到其他应用窗口操作，切回数据不丢（失焦已自动保存）。
4. 边条 ⧉ 弹出应用风格浮层：显示启用插件的图标与名称，点击即打开；底部「管理插件」可跳到设置页。
5. 设置页「插件」卡：列出全部插件（图标/名称/版本/描述），Toggle 停用后边条浮层立即不再显示该插件；「打开」按钮可打开插件；「打开插件目录」「重新扫描」可用。
6. 构建 0 警告 0 错误，测试全绿。
