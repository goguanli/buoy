# 物品柜 v3：分类修复 + 物品照片 + 内置分类 + 自由组合文件柜 开发提示词

> 交付目标：在 v2「文件柜 → 柜内物品」基础上做四件事：
> 1. 修复“不填分类创建的物品在『全部物品』里看不到”；
> 2. 物品支持**非必填**照片；
> 3. 系统自带一组常用物品分类（只做录入建议，不写库）；
> 4. 文件柜可自由组合：一个柜既能直接放物品，也能继续建子文件柜。
>
> 范围硬约束：**只改物品柜功能的代码**（物品柜页、文件柜/物品模型与仓储、物品柜 ViewModel、物品/文件柜编辑窗、物品柜相关测试与服务）。不改看板、人物卡、插件、归档、记录、设置等其它模块。

---

## 1. 问题复现与根因（先修 Bug）

### 1.1 现象

不填写「分类」创建物品后，切到「全部物品」看不到这件物品。

### 1.2 根因

- 数据层与聚合逻辑本身没有问题：`category` 为空会存 NULL，`ItemViewModel.CategoryText` 显示「未分类」，「全部物品」在筛选值为空时不过滤。
- 真正的机制是**筛选状态残留**：分类/位置/状态筛选或搜索框一旦处于非空值，`RebuildItemView` 会把不匹配的新物品筛掉；新建物品后既不清筛选、也不把页码定位到新物品，用户看到的就是“创建成功但列表里没有”。
- v2 的分类下拉只列出“已有物品出现过的分类”，没有「未分类」选项，用户也无法主动把未分类物品筛出来。

### 1.3 修复方案

1. `AddItem` 成功后做一次“保证可见”处理：
   - 若当前搜索词、分类筛选、位置筛选、状态筛选中任一会排除新物品，则把**会排除它的那一项**重置为默认值（搜索清空、分类回「全部分类」、位置回「全部位置」、状态回「全部状态」），不影响仍然兼容的筛选；
   - 重新计算分页，并把页码定位到新物品所在页（`_itemPage` 取新物品在排序结果中的页号），保证列表里立刻能看到它。
2. 分类筛选下拉增加「未分类」选项（仅当当前范围里确实存在未分类物品时出现），选中后只显示分类为空的物品。`Value` 用固定的哨兵值 `__uncategorized__`，显示文案「未分类」。
3. 不改数据库语义，不给旧物品强行补分类。

---

## 2. 物品照片（非必填）

### 2.1 产品决定

1. **照片只做“认得出来”的辅助信息**，不是每条必填；没有照片的物品沿用现在按分类着色的图标块。
2. 照片文件统一放在 `%APPDATA%\Buoy\item-photos`，数据库只存**文件名**；不存绝对路径，换机器/移动目录不产生坏链。
3. 支持格式：`.png / .jpg / .jpeg / .bmp / .gif / .webp`；单张不限制尺寸，界面等比裁切显示。
4. 选择图片后**立即导入并自动保存**（与编辑窗的自动保存语义一致），预览区即时显示；「移除照片」删除记录与文件。照片操作失败不阻断其它字段保存，只是该次照片不生效。
5. 删除物品、批量删除、删除文件柜（含子柜）时，同步删除对应照片文件，避免残留。
6. 照片列在首次启动时通过迁移新增，老物品为 NULL，界面回落到图标，无感知。

### 2.2 存储与展示

- 新增 `ItemPhotoStore`（App/Services）：
  - `RootDirectory = %APPDATA%\Buoy\item-photos`；
  - `IsSupported(path)`、`Import(itemId, sourcePath)`（文件名 `<itemId>.<ext>`，换格式时清掉同 id 旧文件）、`Load(fileName)`（返回冻结的 `BitmapImage`，失败返回 null）、`Delete(fileName)`。
- `Item` 增加 `Photo`（string?，文件名）；`items` 表增加 `photo TEXT`。
- `ItemViewModel` 增加 `Photo`、`HasPhoto`、`PhotoBrush`（`ImageBrush`，UniformToFill；无照片为 null）。
- 展示位置：
  - 列表行：原 30×30 分类图标块改为“有照片显示照片、无照片显示图标”，圆角不变；
  - 网格卡片：36×36 同规则；
  - 编辑窗：预览 88×88 + 「选择图片」「移除照片」两个 Ghost 按钮。
- 编辑窗选择图片：
  - 物品已创建（`_item != null`）：立即 `Import` → `UpdateItem(..., photo)` → 刷新界面；
  - 物品尚未创建（新窗还没填名称）：先记住待导入路径，创建成功后再导入，不产生孤儿文件；未创建就关闭则什么都不发生。

---

## 3. 内置常用分类（只做建议，不写库）

- Core 增加 `ItemCategory` 静态清单（顺序即展示顺序）：
  `工具、耗材、备件、电子配件、线材、办公用品、纸张、清洁用品、收纳、出行、药品、食品、其他`。
- 不向数据库插入分类表/默认记录，不改变任何已有物品的分类值；分类仍是自由文本（≤20 字）。
- 录入建议集合 = 内置清单 + 数据库中已经出现过的分类，去重后按当前区域规则排序（内置清单在前，其它按名称排序）。
- `ItemEditorWindow` 的分类框保留文本框（`MaxLength=20`），右侧加一个「▾」小按钮：
  - 点开是主题化 `ContextMenu`，列出录入建议；
  - 点某项即填入分类框（自动保存照旧）；
  - 仍可直接手输任意分类。
- 分类筛选下拉仍只列“当前范围里出现过的分类”+「未分类」，不把空分类的内置项塞进筛选，避免筛出空列表。

---

## 4. 自由组合的文件柜（可嵌套）

### 4.1 产品决定

1. **一个文件柜 = 可直接放物品的容器 + 可继续容纳子文件柜的容器**，两者同时成立；不做“只能放一种”的柜型区分。
2. 顶层柜、子柜都是 `cabinets` 行，新增 `parent_id`（可空）表达层级；排序仍用 `sort_order`，同一父级内按 `sort_order, id`。
3. 层级没有硬性深度限制，但同一父级下按现有顺序追加；**禁止把柜子移动到它自己或它的后代下面**（防环）。
4. 左栏导航变成**可折叠的树**：
   - 「全部物品」固定在顶部；
   - 有子柜的柜子左侧出现展开箭头（▸/▾），点击只展开/收起，不切换选中；
   - 子柜按层级缩进（每级 +14px），默认全部展开；展开状态只保存在内存，不写设置；
   - 每行右侧仍显示**直属物品件数**；柜子操作（铅笔、右键菜单）保留。
5. 进入某个柜后的内容区：
   - 上方是「子文件柜」区：一排子柜卡片（颜色点 + 名称 + 直属件数 + 子柜数），点击进入；区尾固定一个虚线「＋ 新建子文件柜」卡片——**这是新建子柜的唯一入口**；
   - 下方是该柜直属物品列表/网格；
   - 柜头标题显示层级路径，如「工具柜 / 手工具」；件数胶囊显示直属件数。
6. 「全部物品」仍是跨柜聚合视图：包含所有层级的物品；柜名徽标显示**完整路径**（如「工具柜 / 手工具」），搜索也匹配完整路径。
7. 物品的「所属文件柜」下拉列出全部柜子并显示层级路径，便于把物品移动到任意层级的柜子。
8. 编辑文件柜新增「上级文件柜」下拉：
   - 选项含「（顶层）」+ 除自己及后代之外的所有柜（路径显示）；
   - 改动即时保存，相当于移动/提升层级。
9. 删除文件柜 = 删除该柜、其全部子柜、以及这些柜里的全部物品；确认文案必须给出子柜数与物品总数：
   「删除文件柜『X』？其中 N 个子文件柜、共 M 件物品会一并删除，此操作不可撤销。」
10. 统计口径：页签徽标「全部物品数」= 所有层级物品总数；左栏柜行数字 = 直属物品数；子柜卡片显示自己的直属件数。

### 4.2 数据与迁移

- `cabinets` 表新增：`parent_id INTEGER REFERENCES cabinets(id) ON DELETE CASCADE`；
  - 新建库 Schema 直接包含该列；
  - 老库 `EnsureColumn(connection, "cabinets", "parent_id", "INTEGER REFERENCES cabinets(id) ON DELETE CASCADE")`，默认 NULL = 顶层；
  - 新增索引 `CREATE INDEX IF NOT EXISTS ix_cabinets_parent ON cabinets(parent_id)`。
- `items` 表新增 `photo TEXT`（同上，默认 NULL）。
- 迁移必须幂等，重复启动不重复加列/建索引；不做任何数据重写。

### 4.3 仓储（`ItemRepository`）

- `LoadCabinets()` 返回 `ParentId`。
- `AddCabinet(name, color, long? parentId = null)`：校验 parent 存在。
- `UpdateCabinet(id, name, color, long? parentId)`：校验 parent 存在、不能是自己、不能是自己的后代（向上追溯 parent 链）。
- `DeleteCabinet(id)`：先递归收集该柜及所有后代的 id，再在同一事务里删除这些柜的物品、最后删除柜行；不依赖外键是否开启。
- `Add(...)` / `Update(...)` 增加 `photo` 参数；`Load` 读取 `photo`。
- 现有校验长度不变：柜名 ≤30、物品名 ≤60、位置 ≤60、数量 ≤20、备注 ≤200、分类 ≤20。

### 4.4 ViewModel（`BoardViewModel` 物品区域）

- `CabinetViewModel` 增加：`ParentId`、`Depth`、`HasChildren`、`IsExpanded`、`Indent`（左缩进 Thickness）、`DisplayPath`（「A / B / C」）、`CountText`（直属件数）。
- `Cabinets` 仍为扁平的 `ObservableCollection<CabinetViewModel>`，按树前序展开，供左栏 `ItemsControl` 直接渲染；`_expandedCabinetIds` 控制折叠。
- `ToggleCabinet(long id)`：切换展开状态后重建 `Cabinets`（不重新读库）。
- `AllCabinetOptions`：全部柜子的路径选项（供物品/文件柜编辑窗下拉），不受展开状态影响。
- `SubCabinets`：当前选中柜的直属子柜（供内容区卡片）。
- `CabinetParentOptions(long? excludeCabinetId)`：编辑文件柜时的上级候选（排除自己与后代）。
- `DescendantSummary(cabinet)`：返回子柜数、物品总数，供删除确认文案。
- `DeleteCabinet` 删除前收集该子树里所有物品的照片文件名，删除成功后逐个删照片。
- `DeleteItem` / `DeleteSelectedItems` 同步删照片。
- `ItemViewModel.CabinetName` 改为**完整路径**（全部视图的柜名徽标、搜索匹配都用它）。
- `AddItem` 按第 1 节做“保证可见”的筛选重置与页码定位。

---

## 5. 界面结构（WPF，沿用现有白色主题）

### 5.1 左栏文件柜树（宽 208 不变）

- 行高 40、圆角 9、色点 + 名称 + 件数徽标的既有视觉保留。
- 新增：展开箭头（仅 `HasChildren` 显示，点击切换，不触发选中）、按 `Depth` 缩进、名称单行省略。
- 右键菜单增加「新建子文件柜」不重复放置（新建子柜只在内容区入口提供，避免多入口）。

### 5.2 内容区（柜内视图）

- 柜头：路径标题 + 「共 N 件」胶囊 + 「＋ 新增物品」。
- 新增「子文件柜」区（仅柜内视图）：
  - 小标题「子文件柜」+ 数量；
  - 子柜卡片：宽 150、高 64、圆角 10、左色点、名称、`X 件 · Y 个子柜`；点击 `SelectCabinet`；
  - 末尾虚线卡片「＋ 新建子文件柜」：点击打开 `CabinetEditorWindow`，预填上级 = 当前柜；
  - 没有子柜时该区只显示这张虚线卡片（不隐藏入口）。
- 物品列表/网格、筛选、分页、批量选择沿用现有结构；仅把图标块换成照片/图标二选一，柜名徽标换成完整路径。
- 空态文案按层级微调：「这个文件柜还是空的」+「点右上角『新增物品』，或先建一个子文件柜分类存放。」

### 5.3 编辑窗

- `ItemEditorWindow`（宽 480，高度按新增照片区调整，约 700）：
  - 新增「照片（选填）」区：88×88 预览 + 选择/移除；
  - 分类框右侧「▾」建议菜单；
  - 所属文件柜下拉显示层级路径。
- `CabinetEditorWindow`：
  - 新增「上级文件柜」下拉（顶层 + 候选路径）；
  - 新建时若从子柜入口打开，默认上级 = 当前柜；
  - 原有名称/颜色与自动保存逻辑不变。

---

## 6. 验收清单

- [ ] 不填分类创建物品：无论当前筛选/搜索是什么状态，创建后都能在列表里立刻看到；「全部物品」里也能看到并显示「未分类」。
- [ ] 分类筛选出现「未分类」选项，选中后只剩未分类物品；「全部分类」包含未分类。
- [ ] 选择照片后立即预览并自动保存；重启后仍在；移除照片后文件被删除；无照片物品显示原图标。
- [ ] 删除物品/批量删除/删除含子柜的文件柜后，`%APPDATA%\Buoy\item-photos` 不残留对应文件。
- [ ] 分类框「▾」列出内置分类 + 已用分类；点选填入；手输任意分类仍可保存。
- [ ] 新建子文件柜：左栏出现缩进子行、默认展开；父柜内容区出现子柜卡片；点击卡片进入子柜。
- [ ] 三层嵌套（柜 → 子柜 → 孙柜）导航、路径标题、全部物品路径徽标正确。
- [ ] 编辑文件柜可改上级（移动/提升），不能选自己或后代；移动后左栏层级即时更新。
- [ ] 删除父柜：确认文案含子柜数与物品总数；确认后整棵子树与照片全部删除。
- [ ] 各层级物品的增删改、跨柜移动、筛选、搜索、分页正常；页签徽标 = 全部层级物品总数。
- [ ] `dotnet build -c Release` 0 警告 0 错误；`dotnet test -c Release` 全绿。
- [ ] 老库自动迁移：`cabinets.parent_id`、`items.photo`、索引就位，重复启动无变化，原数据语义不变。

---

## 7. 实现步骤

1. 写本提示词（本文）→ 出 `design/item-cabinets-v3.html` 并在浏览器双宽度点通。
2. Core：`Item.Photo`、`Cabinet.ParentId`、`ItemCategory` 内置清单。
3. Data：Schema + 迁移（parent_id / photo / ix_cabinets_parent）；`ItemRepository` 嵌套柜、递归删除、照片字段。
4. App/Services：`ItemPhotoStore`。
5. ViewModel：`CabinetViewModel` 层级字段、`ItemViewModel` 照片与完整路径、`BoardViewModel` 树展开/子柜/删除摘要/照片清理/新建可见性修复/未分类筛选。
6. Windows：`MainWindow` 物品柜页（左栏树、子柜卡片、照片展示）、`ItemEditorWindow`（照片、分类建议、路径下拉）、`CabinetEditorWindow`（上级下拉）。
7. 测试：仓储嵌套/级联/照片往返 + ViewModel 未分类可见、筛选重置、层级/路径/子柜。
8. Release 构建、全量测试、临时副本库实机验收；真实库操作前先备份三件套。

## 8. 允许改动的文件（范围边界）

- `src/Buoy.Core/Models/Item.cs`、`Cabinet.cs`、新增 `ItemCategory.cs`
- `src/Buoy.Data/BuoyDatabase.cs`（仅 items/cabinets 的 Schema 与迁移段）
- `src/Buoy.Data/ItemRepository.cs`
- `src/Buoy.App/Services/ItemPhotoStore.cs`（新增）
- `src/Buoy.App/ViewModels/ItemViewModel.cs`
- `src/Buoy.App/ViewModels/BoardViewModel.cs`（仅物品柜相关字段/属性/方法）
- `src/Buoy.App/Windows/MainWindow.xaml` / `.xaml.cs`（仅物品柜页模板与事件）
- `src/Buoy.App/Windows/ItemEditorWindow.xaml` / `.xaml.cs`
- `src/Buoy.App/Windows/CabinetEditorWindow.xaml` / `.xaml.cs`
- `tests/Buoy.Core.Tests/ItemRepositoryTests.cs`
- `tests/Buoy.App.Tests/`（仅新增物品柜 ViewModel 测试）
- `docs/item-cabinets-v3-prompt.md`、`design/item-cabinets-v3.html`

不改：看板/泳道/任务/人物/插件/归档/记录/设置/统计/安装器/插件目录。
