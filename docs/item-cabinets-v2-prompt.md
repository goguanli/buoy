# 物品柜 v2：文件柜 + 柜内物品 开发提示词

> 交付目标：把「一条记录 = 一个物品 + 自由文本位置」的扁平登记，升级为「文件柜（容器）→ 柜内物品」两层结构。
> 本文是 v2 的唯一实现依据，取代 `docs/item-cabinet-prompt.md` 中的列表与分组方案；旧文档关于入口、便签分工、持久化的原则继续有效。

## 1. 为什么要改

v1 的每条记录都要求手填「位置」，位置相同也只靠文本分组。物品一多：

- 找不到"有哪些柜子 / 哪个柜子装了什么"的全局概念；
- 同一柜子的名字要反复输入，写错一个字就会裂成两个分组；
- 列表按位置平铺，柜子多了以后滚动很长，无法先选柜再找物。

v2 的核心动作变成：**先建文件柜 → 进柜子添加物品 → 需要时在全部物品里搜索**。文件柜是唯一的"家"，物品不能再游离在柜外。

## 2. 产品决定（含理由）

1. **文件柜成为一等实体，物品必须归属一个文件柜**
   - 理由：物理世界里物品一定放在某个柜子/抽屉/箱子里；先有容器再放物品，符合直觉，也天然解决同名位置分裂问题。
   - 不做"未归档"伪柜：迁移时把旧位置直接变成文件柜，新物品只能在选中的柜内添加。
2. **柜内位置改为选填**
   - 字段从「位置」改为「柜内位置」，例如「第 2 层 · 左侧」「红盒」「抽屉 B」，可空。
   - 理由：柜子已经承担"在哪"的主要信息，层/格是锦上添花，强制填写只会增加录入负担。
3. **左侧文件柜栏 + 右侧内容区**
   - 左栏常驻「全部物品」+ 所有文件柜（色点 + 名称 + 件数）+ 底部「＋ 新建文件柜」。
   - 理由：柜子数量有限、需要频繁切换；左栏固定宽度比顶部下拉更易扫视，也符合文件柜的心智模型。
4. **「全部物品」保留跨柜搜索，但只读聚合**
   - 全部视图按文件柜分组展示，用于"我不记得放哪个柜了"的场景；新增物品必须先选中某个柜。
   - 理由：全局速查是 v1 最有价值的能力，不能因为分层而丢掉；但全局新增会逼用户选柜，不如进柜再加顺手。
5. **文件柜有颜色，自动分配、可改**
   - 颜色只用于左侧色点和柜头标识，帮助在多个柜子间快速定位；不参与任何状态语义。
6. **移动物品 = 编辑弹窗里改「所属文件柜」**
   - 理由：拖拽跨柜在列表里容易误操作，弹窗一次改清楚，且可以同时改其他字段。
7. **删除文件柜是危险操作，确认文案必须带件数**
   - 「删除文件柜「X」？柜内 N 件物品会一并删除，此操作不可撤销。」
   - 删除后自动回到「全部物品」；删掉最后一个柜子时进入"还没有文件柜"空态。
8. **不做的**
   - 不做柜内层/格的结构化建模、不做柜子排序拖拽、不做批量导入导出界面、不把物品接进统计页。

## 3. 数据模型与迁移

### 3.1 新表

```sql
CREATE TABLE IF NOT EXISTS cabinets (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    color TEXT NOT NULL DEFAULT '#4C8DFF',
    sort_order INTEGER NOT NULL DEFAULT 0,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

-- items 新结构
CREATE TABLE IF NOT EXISTS items (
    id TEXT PRIMARY KEY,
    cabinet_id INTEGER NOT NULL REFERENCES cabinets(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    spot TEXT,
    quantity TEXT,
    note TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_items_cabinet ON items(cabinet_id, name);
```

- `cabinet_id` 必填（代码层保证）；`spot` 可空；删除柜子级联删除柜内物品。
- 排序：柜子按 `sort_order, id` 升序；柜内物品按名称升序。

### 3.2 老库迁移（`BuoyDatabase.Migrate`，启动时自动执行）

旧库特征：`items` 有 `location TEXT NOT NULL`，没有 `cabinets` 表。步骤：

1. `CREATE TABLE IF NOT EXISTS cabinets`（Schema 已包含）。
2. `EnsureColumn(items, 'cabinet_id', 'INTEGER REFERENCES cabinets(id) ON DELETE CASCADE')`。
3. `EnsureColumn(items, 'spot', 'TEXT')`。
4. 若 `items.location` 存在：
   - `DROP INDEX IF EXISTS ix_items_location`（旧索引引用 location，必须先删）；
   - 对每个去重后的 Trim 后非空 location：按出现顺序（`MIN(id)` 或首次出现排序）插入 `cabinets`（name=该文本，color 按调色板循环，sort_order 递增）；
   - `UPDATE items SET cabinet_id = (SELECT id FROM cabinets WHERE name = trim(items.location))`；
   - `UPDATE items SET spot = NULL WHERE spot IS NULL`（保持选填语义）；
   - `DROP COLUMN location`。
   - location 为空的历史脏数据归入名为「未归档」的文件柜。
5. 新建库没有 location 列，迁移自然跳过。
6. 迁移必须在单个事务中完成，失败则整体回滚（不得出现只有 cabinets 没有归属的物品）。

调色板沿用 `BoardViewModel.StagePalette` 同一组颜色：`#4C8DFF, #7FB0FF, #B07CFF, #F5A524, #FF7A5C, #33D69F, #FF5D6C, #7F8EA6`。新柜取当前柜数对调色板取模。

### 3.3 Core / 仓储

```csharp
public sealed class Cabinet
{
    public long Id { get; init; }
    public string Name { get; init; }
    public string Color { get; init; }          // #RRGGBB
    public int SortOrder { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class Item
{
    public string Id { get; init; }
    public long CabinetId { get; init; }
    public string Name { get; init; }
    public string? Spot { get; init; }
    public string? Quantity { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}
```

`ItemRepository` 扩展（柜与物品同居一个仓储，领域内聚）：

- `LoadCabinets()`：按 `sort_order, id` 返回全部柜子；
- `AddCabinet(name, color)` / `UpdateCabinet(id, name, color)` / `DeleteCabinet(id)`（先显式 `DELETE FROM items WHERE cabinet_id=$id`，再删柜；即使外键关闭也不留孤儿）；
- `Load(long? cabinetId = null)`：`null` 返回全部（用于全部视图与导出），传 id 只返回该柜；
- `Add(cabinetId, name, spot, quantity, note)`：名称必填；柜子必须存在；
- `Update(id, cabinetId, name, spot, quantity, note)`：同一方法内支持跨柜移动；
- `Delete(id)` 保持原语义。

校验与长度：柜名 ≤ 30、物品名 ≤ 60、柜内位置 ≤ 60、数量 ≤ 20、备注 ≤ 200；全部 Trim；空字符串存 NULL。柜名允许重名（与文件柜现实一致），不做唯一约束。

导出 JSON：新增顶层 `cabinets` 数组；`items` 改为输出 `CabinetId / Name / Spot / Quantity / Note / CreatedAt / UpdatedAt`。

## 4. 界面结构（看板「物品柜」页）

整页改为左右两栏，外层沿用现有页签内容区。

### 4.1 左栏：文件柜导航（宽 208）

- 顶部入口「全部物品」：图标 ▤ + 文本 + 总件数徽标；选中时浅蓝底。
- 分区标题「文件柜」+ 柜子数量。
- 柜子行（高 40，圆角 9）：
  - 左侧 8px 色点（柜子颜色）；
  - 名称（单行省略）；
  - 右侧件数徽标「N」；
  - 悬停浅底，显示铅笔小按钮；右键菜单：「编辑文件柜」「删除文件柜」；
  - 选中：浅蓝底 + 名称变强调色，色点加一圈淡色光晕。
- 底部占位后固定「＋ 新建文件柜」按钮（Ghost 风格，宽 100%）。
- 柜子多时左栏自身滚动，按钮固定可见。

### 4.2 右栏：内容区

**无文件柜空态**（`CabinetCount == 0`）

- 居中：54px 图标 + 「还没有文件柜」+ 说明「先建一个文件柜，比如：工作台、样品柜、文件柜」+ 主按钮「新建文件柜」。

**柜头**（选中「全部物品」或某个柜时都有）

- 左侧：色块/图标（全部视图用强调色 ▤）+ 标题（柜名或「全部物品」，17px SemiBold）+ 件数胶囊「N 件」。
- 右侧操作（仅柜内视图）：「编辑」Ghost（改名/颜色）、「删除」Ghost（红色）。

**快速添加行**（仅柜内视图）

- 物品名称（占满剩余宽度，占位「添加物品，比如：游标卡尺」）
- 柜内位置（宽 210，占位「柜内位置，选填：第 2 层 · 左侧」）
- 数量（宽 92，占位「数量」）
- 「添加」主按钮
- 任一输入框回车提交；名称必填，柜内位置/数量可空。错误红字显示 2 秒。
- 全部视图不显示此行，改为一行浅色提示：「选择左侧文件柜后，可在柜内添加物品」。

**查找栏**

- 左：`共 N 件 · 柜内位置 M 处`（全部视图为 `共 N 件 · M 个文件柜`）。
- 右：搜索框（宽 240，放置「搜索物品…」），即时过滤。
- 搜索字段：物品名、柜内位置、数量、备注；全部视图额外匹配柜名。

**物品列表**

- 柜内视图：单张白色圆角卡片，行高约 42：
  - 名称（12 SemiBold）+ 数量胶囊 + 柜内位置胶囊（有值才显示）；
  - 备注灰色单行省略（有值才显示）；
  - 右侧更新时间（MM-dd HH:mm）与「编辑」「删除」；
  - 悬停浅灰底；行间细分割线。
- 全部视图：按文件柜分组的卡片，组头 = 色点 + 柜名（可点击，点击后切到该柜）+ 件数；组内行同上，行内额外显示柜内位置。
- 空态：
  - 柜内无物品：「这个文件柜还是空的」+「在上方输入物品名称，回车就能添加。」
  - 搜索无结果：「没有匹配的物品」+「换个关键词，或清空搜索。」
  - 无文件柜：见 4.2 的无柜空态，不显示搜索栏。

**排序**

- 柜名、物品名按当前区域规则（`zh-Hans-CN`）升序；柜内先按名称，再按更新时间倒序。
- 文件柜顺序按 sort_order；新建柜排到最后。

## 5. 弹窗

### 5.1 新建 / 编辑文件柜（`CabinetEditorWindow`，宽 420）

- 标题：新建 →「新建文件柜」，编辑 →「编辑文件柜」。
- 字段：
  - 名称（必填，≤30，预填当前名）；
  - 颜色：8 个圆形色点一排，点击选中（选中加 2px 白内圈 + 外圈强调色）；默认取下一个未使用颜色。
- 校验：名称为空不提交，红字「请填写文件柜名称」。
- 底部：取消 / 保存；Esc 取消；Enter 保存；无系统标题栏、居中主窗口，样式与 `ItemEditorWindow` 一致。

### 5.2 编辑物品（改造 `ItemEditorWindow`，宽 480）

- 字段顺序：
  1. 名称（必填，≤60）；
  2. 所属文件柜（下拉，列出全部柜子，默认当前柜；可跨柜移动）；
  3. 柜内位置（选填，≤60，占位「第 2 层 · 左侧 / 红盒 / 抽屉 B」）；
  4. 数量（选填，≤20）；
  5. 备注（多行，≤200）。
- 保存后列表、计数、左侧柜件数即时刷新；若移动到别的柜，当前柜列表里该物品消失，目标柜件数 +1。
- 下拉框用现有 `ComboBox` 样式，不引入第三方控件。

### 5.3 删除确认

- 物品：「删除物品「名称」？登记信息会一并移除。」
- 文件柜：「删除文件柜「名称」？柜内 N 件物品会一并删除，此操作不可撤销。」
- 均为 MessageBox Yes/No，默认 No。

## 6. ViewModel 结构

`BoardViewModel` 物品相关改造：

- 集合：
  - `ObservableCollection<CabinetViewModel> Cabinets`（含 IsSelected，供左栏高亮）；
  - `ObservableCollection<ItemViewModel> CabinetItems`（柜内视图的行）；
  - `ObservableCollection<ItemGroupViewModel> ItemGroups`（全部视图，按柜分组）。
- 状态：`_selectedCabinetId`（0 = 全部）、`_itemSearch`。
- 属性：
  - `ItemAllCount`（页签徽标/全部件数）、`CabinetCount`、`HasCabinets`；
  - `SelectedCabinetName`、`SelectedCabinetColorBrush`、`SelectedCabinetCountText`；
  - `IsItemAllMode`、`IsItemCabinetMode`；
  - `ItemSummaryText`、`ItemEmptyTitle`、`ItemEmptyHint`；
  - `CabinetItemsVisible`、`ItemGroupsVisible`、`ItemListVisible`。
- 方法：
  - `SelectCabinet(long id)`；
  - `AddCabinet(string name, string color)` / `UpdateCabinet(...)` / `DeleteCabinet(CabinetViewModel cabinet)`；
  - `AddItem(long cabinetId, string name, string? spot, string? quantity, string? note)`;
  - `UpdateItem(ItemViewModel item, long cabinetId, ...)`；
  - `DeleteItem(ItemViewModel item)`；
  - `SetItemSearch(string search)`；
  - `ReloadItems()` 同时重建 Cabinets、当前视图与计数。
- 选择规则：启动默认选中「全部物品」；新建柜后自动选中新柜；删除当前柜后回到全部；当前选中的柜被外部删除时回退到全部。
- 全部模式下新增不可用（页面不显示快速添加行），避免无柜可归。
- 柜件数 = 该柜内物品数；页签徽标 = 全部物品数。

## 7. 交互细节

- 左栏切换柜子后，搜索关键词保留并作用于新柜；柜内无匹配时显示"没有匹配的物品"。
- 全部视图搜索命中柜名时，显示该柜全部物品还是仅命中行？统一为：只显示命中行，组头保留柜名与"命中 N 件"。
- 保存/删除后左栏件数、页签徽标、当前柜头件数同步更新，无需手动刷新。
- 新建柜：名称为空不提交；成功后左栏出现新柜、自动选中、焦点落到快速添加的名称框。
- 删除最后一个柜后：右栏进入无柜空态，页签徽标归 0（物品已级联删除）。
- 从全部视图点组头柜名 → 切到该柜视图。
- 所有数据写 SQLite，重启完整保留；旧库首次启动自动迁移，用户无需操作。

## 8. 验收清单

- [ ] 旧库启动：原 `items.location` 全部变成文件柜，物品归属正确，旧位置字段不再出现在界面上；迁移后重启结果一致。
- [ ] 空库启动：物品柜页显示"还没有文件柜"，页签徽标 0；新建文件柜后进入柜内空态。
- [ ] 新建 3 个文件柜：左栏按创建顺序显示，颜色不同，件数 0；重命名、改颜色即时生效。
- [ ] 柜内快速添加 3 件物品（含空/非空柜内位置、数量），列表、柜件数、页签徽标正确。
- [ ] 全部视图按柜分组，组头件数正确；点组头切到该柜。
- [ ] 搜索：柜内匹配名称/位置/数量/备注；全部视图还能匹配柜名；无结果文案正确。
- [ ] 编辑物品改名/改柜内位置/改数量/备注后即时刷新。
- [ ] 编辑物品切换所属文件柜：原柜件数 -1，新柜件数 +1，列表归属正确。
- [ ] 删除物品二次确认，取消不删，确认后计数减少。
- [ ] 删除文件柜确认文案含件数；确认后柜与柜内物品一起消失，回到全部视图；删最后一个柜进入无柜空态。
- [ ] 重启程序：文件柜、颜色、物品、柜内位置、数量、备注全部保留。
- [ ] 导出 JSON 含 `cabinets`，`items` 带 `cabinetId` 与 `spot`。
- [ ] `dotnet test` 全绿（柜 CRUD、物品归属/跨柜移动、级联删除、旧库迁移）。
- [ ] 白色主题下所有新控件无深色残留。

## 9. 实现步骤

1. Core：新增 `Models/Cabinet.cs`，改造 `Models/Item.cs`。
2. Data：Schema 增加 cabinets 与新 items 结构；写迁移（建柜、回填 cabinet_id、删旧列/索引）；重写 `ItemRepository`。
3. 测试：新建 `CabinetRepositoryTests`（或并入 `ItemRepositoryTests`），补旧库迁移用例。
4. App/ViewModel：`CabinetViewModel`、`ItemViewModel` 重构、`ItemGroupViewModel` 改为柜分组；`BoardViewModel` 增删改查与视图状态。
5. App/UI：MainWindow 物品柜页左右布局；新增 `CabinetEditorWindow`；改造 `ItemEditorWindow`；更新页签徽标与空态。
6. 构建、单元测试、实机验收（先备份库），完成后还原真实库并核对 SHA256。

## 10. 构建与测试命令（本机）

```bash
"C:\Program Files\dotnet\dotnet.exe" build src/Buoy.App/Buoy.App.csproj -c Debug
"C:\Program Files\dotnet\dotnet.exe" test tests/Buoy.Core.Tests/Buoy.Core.Tests.csproj
```

实机验收前备份 `%APPDATA%\Buoy\buoy.db`（含 `-wal`、`-shm`），验收后还原并核对 SHA256。