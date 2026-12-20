# 人物卡模块 + 表单提示框化 + 进度条重设计 开发提示词

> 交付目标：解决三个问题——① 表单校验提示太隐蔽（一行小红字，出错字段在哪都看不出来）；② 负责人/参与人是自由字符串，重名无法区分、头像千篇一律、无法按人管理；③ 任务详情的进度条满幅拉通、刻度不可点、分段线语义误导。②要做成**完整的人物卡模块**：独立页签管理 + 任务内选人 + 旧数据自动迁移。

---

## 1. 现状问题

### 1.1 校验提示不可见【任务详情】
- 出错时只在窗口底部显示一行 10.5px 红字（`ErrorText`），离出错字段可能隔着整个表单；
- 「开始时间不能晚于结束时间」这类错误，用户视线在日期字段上根本看不到；
- 表单无效时点「关闭」被 `Window_Closing` 静默取消，除小红外**没有任何反馈**，像按钮失灵。

### 1.2 人员是自由字符串
- `tasks.owner` 是一串文字、`tasks.members` 是逗号分隔名字（`BoardRepositoryTests` 直接断言字符串）；
- 重名无法区分；头像一律灰色底 + 首字，无个性；无法回答「这个人身上有哪些任务」；
- 输入框手打名字，错别字产生脏数据（如「啊啊」）。

### 1.3 进度条不合理【任务详情·任务进展区】
- 滑杆占满整行（~900px）配 0-100 的取值，视觉过重、thumb 常年在最右端顶边；
- 下方 0/25/50/75/100 刻度**纯装饰不可点**；
- 4 条分段线暗示「每段 25%」的吸附语义，实际取值是任意整数，误导；
- 数值胶囊在右上角，离交互位置远。

---

## 2. 产品决定（按此实现）

### 2.1 表单提示 = 字段红框 + 底部提示框（toast）

**不用 MessageBox 弹窗打断**：编辑窗口的校验是打字过程中持续触发的，弹窗会打断输入。采用两层：

1. **字段红框**：出错控件叠加红色描边（Adorner，1.5px `#D94550`，圆角随控件），修正后立即消失；
2. **提示框（toast）**：窗口底部居中浮层——深色底 `#E61B2430`、白字、⚠ 前缀、圆角 9、淡入淡出、3.5s 自动消失；新提示覆盖旧提示；不挡操作（IsHitTestVisible=false）。
3. 点「关闭」被校验阻止时：toast 文案为「{错误原因}，关闭已阻止——请先修正」，红框同时标出字段。
4. 移除旧的底部常驻红字 `ErrorText`（TaskEditorWindow / CabinetEditorWindow / ItemEditorWindow 三处统一）。
5. 实现为一个可复用静态工具 `UiHint`：`UiHint.ShowError(anchor, message)`（红框 + toast）、`UiHint.ClearErrors(window)`；红框用 `ErrorOutlineAdorner`，toast 用按窗口托管的 Popup，调用方零 XAML 改动。

### 2.2 人物卡模块（完整功能）

**数据模型**
- 新表 `persons`：`id TEXT PK`、`name TEXT NOT NULL`、`color TEXT NOT NULL`、`note TEXT`、`sort_order INTEGER`、`created_at/updated_at TEXT`；允许同名（选择时靠备注区分），不设唯一约束。
- `tasks` 新增 `owner_id TEXT`；`members` 列改存 JSON 人员 id 数组（如 `["p1","p2"]`）。旧 `owner` 字符串列保留在库里但代码不再读写。
- **自动迁移**（启动时，settings 标记 `persons.migrated=1` 防重复）：遍历 tasks，把 owner 字符串、members 逗号名字按名称去重 get-or-create 成人物卡（颜色按 Cabinet.Palette 顺序轮换），回写 owner_id 与 members JSON。迁移保证旧任务人员不丢失。
- `TaskItem` 增加 `OwnerId`、`MemberIds`；`Owner`/`Members` 继续存在但变为**解析后的显示名**（LoadBoard 时 JOIN persons 得到），下游展示代码尽量少改。
- `TaskEdit` 改为 `OwnerId`（string?）+ `MemberIds`（IReadOnlyList\<string\>），不再传字符串。
- 导出 JSON：新增 `persons` 数组；任务里输出 `owner_id/member_ids` 与解析后的名字。

**人物卡属性**：姓名（必填）+ 颜色（8 色调色板，与泳道/文件柜同款）+ 备注（选填，如「后端」「客户 A」）。头像 = 颜色底 + 姓名首字，白字。

**人物页签**（主窗口新增，位于「看板」之后，带数量角标）：
- 顶部一行：快速添加「输入姓名，回车即建」（颜色自动轮换，捕获类交互，无保存按钮）+ 搜索框（>8 人时显示）；
- 卡片网格（WrapPanel）：每张卡 = 头像 + 姓名 + 备注 + 「N 个任务」计数；hover 出现 编辑✎ / 删除🗑 图标；点击卡片 = 编辑弹窗；
- 删除人物卡：被任务引用时确认框明示「N 个任务的负责人/参与人引用会一并清空，并记入各自流程」；删除后任务引用清空 + 每个受影响任务写一条流水「人员：移除人物卡「{名}」」；
- 空态引导文案；
- 编辑弹窗 `PersonEditorWindow`：名称/颜色/备注，**即时生效 + 关闭**（沿用文件柜编辑窗的保存模型），从人物页签（编辑）与任务编辑器（就地新建）共用。

**任务详情·选人**（替换两个 TextBox）：
- **负责人** = 人物卡单选 chip：显示所选卡的头像圆点 + 姓名 + ×清除；点击 chip → 人物选择浮层（单选模式）；
- **参与人** = 人物卡多选 chips：每个 chip 带头像圆点 + 姓名 + ×移除，行尾「＋」→ 人物选择浮层（多选模式）；
- 浮层（Popup）：搜索框（>8 人时显示）+ 卡列表行（头像圆点 + 姓名 + 备注；单选：点行即选并收起；多选：点行勾选/取消、保持展开、底部「完成」收起）+ 底部「＋ 新建人物卡」→ 打开 PersonEditorWindow（新建模式）→ 建成后自动选中；
- 校验不变：负责人允许为空。

**看板卡片**：负责人头像底色改用人物卡颜色（不再是统一灰色）；头像 tooltip 仍显示「负责人：{名}」。

### 2.3 进度条重设计（任务详情·任务进展区）

- 改为**紧凑单行**：`进度` 标签 + 滑杆（固定宽 280，无分段线：SegmentCount=1、DividerBrush 透明，TrackThickness=6）+ 数值胶囊（紧贴滑杆右侧，即原 100% 徽章）；
- 其下一行放**可点击快捷档位 chips：`0 / 25 / 50 / 75 / 100`**，点击即设值；当前值等于档位时该 chip 高亮——替代原不可点刻度行，既给参照又能一键设值；
- 删除满幅滑杆与底部刻度 TextBlock 行；
- 边条面板行滑杆不动（已是紧凑形态）。

---

## 3. 不做什么

- 不做人物头像图片上传（首字母色块即可）；
- 不做成员角色/权限分级（负责人 + 参与人两级够用）；
- 不做看板按人筛选（记入后续需求）；
- 不动边条面板的任务行结构。

## 4. 涉及文件

| 层 | 文件 |
| --- | --- |
| Core | 新增 `Models/Person.cs`；`TaskItem` 加 OwnerId/MemberIds；`TaskEdit` 改签名 |
| Data | `BuoyDatabase`：persons 表 + owner_id 列 + 迁移；`BoardRepository`：persons CRUD、LoadTasks 解析、UpdateTask 按人比较与流水、DeletePerson 清引用 |
| App·提示 | 新增 `Controls/UiHint.cs` + `Controls/ErrorOutlineAdorner.cs`；TaskEditor/CabinetEditor/ItemEditor 接入，删 ErrorText |
| App·人物 | MainWindow 新增人物页签；新增 `Windows/PersonEditorWindow.xaml(.cs)`；TaskEditorWindow 选人浮层 |
| App·进度 | TaskEditorWindow 任务进展区重排 + 档位 chips |
| ViewModels | BoardViewModel：Persons 集合与增删改；TaskCardViewModel 头像颜色 |
| Tests | BoardRepositoryTests：迁移用例 + persons CRUD + 引用清理 + TaskEdit 新签名适配 |

## 5. 验收标准

1. 任务详情填出「开始 > 结束」：日期字段出现红框，底部弹出 toast「开始时间不能晚于结束时间」；点「关闭」被阻止时 toast 明说「关闭已阻止」；修正后红框即时消失；旧式底部红字不再出现。
2. 主窗口出现「人物」页签：回车即建人物卡（颜色自动分配）；卡片显示头像/姓名/备注/任务数；搜索可用；编辑即时生效；删除有确认且清空任务引用并写流水。
3. 任务详情负责人/参与人只能从人物卡选择或就地新建；保存后看板卡片头像颜色与人物卡一致。
4. 用旧库（含字符串 owner/members 的任务）启动：自动生成人物卡并完成引用，原任务显示的人名不变。
5. 进度区为「280px 滑杆 + 数值胶囊 + 0/25/50/75/100 可点档位」，无刻度行、无分段线；点档位即设值且档位高亮跟随。
6. 导出 JSON 含 persons 数组。
7. 全解决方案构建 0 警告 0 错误，测试全绿。
