# 边条竖向统计胶囊 开发提示词

> 交付目标：边条停靠在左/右（竖向）时，「任务 / 未完成 / 逾期 / 紧急」四个统计恢复为胶囊样式，与顶部/底部横向边条的统计胶囊保持一致；不改数据、筛选逻辑和拖拽行为。

## 一、现象

- 横向边条（顶部/底部）：每个统计都是「浅色底 + 1px 同色描边 + 两端全圆」的胶囊，整块可点。
- 竖向边条（左侧/右侧）：统计只有标签和数字，默认透明，只有鼠标悬停才出现浅灰底；四个统计之间是一条 22px 分隔线，视觉上是裸文字。
- 因此边条一放到左右两侧，「任务」等统计就失去胶囊效果。

## 二、根因

`src/Buoy.App/Windows/EdgeBarWindow.xaml` 里两套统计样式不统一：

- 竖向统计用 `BarStatButton`：`Background=Transparent`、无边框、`CornerRadius=9`，只在悬停/按下时上底色。
- 横向统计用 `BarStatPill` / `BarStatPillAccent` / `BarStatPillWarning` / `BarStatPillDanger`：`ChipBrush` 底 + `BorderSoftBrush` 描边 + `CornerRadius=15`，颜色按语义区分。
- 此前界面装修只统一了横向统计，竖向仍沿用旧的裸文字样式。

## 三、目标（用户视角）

1. 左右停靠时四个统计都是完整胶囊：浅底、细描边、两端全圆，一眼看出可点击筛选。
2. 语义色与横向一致：
   - 任务：中性灰蓝底 + 灰蓝描边，数字用正文色；
   - 未完成：浅蓝底 + 蓝描边；
   - 逾期：浅橙底 + 橙描边；
   - 紧急：浅红底 + 红描边。
3. 四个胶囊尺寸统一，竖排整齐；悬停变深、按下高亮，反馈保留。
4. 不改边条宽度、胶囊长度自适应、悬停预览、点击筛选和拖拽逻辑。

## 四、具体改动

1. `BarStatButton` 改为竖向胶囊基样式：
   - 尺寸：宽 42（58 − 左右各 8 内边距）、高 52、`Margin=0,3`、`Padding=0,5`；
   - 外观：`Background=ChipBrush`、`BorderBrush=BorderSoftBrush`、`BorderThickness=1`、`CornerRadius=21`（宽的一半，形成胶囊端）；
   - 模板 `Border` 绑定 `Background/BorderBrush/BorderThickness`；
   - 交互：悬停 `TrackBrush`，按下 `AccentSoftBrush` + `AccentLineBrush`。
2. 新增语义变体（均 `BasedOn="{StaticResource BarStatButton}"`）：
   - `BarStatCapsuleAccent`：`AccentSoftBrush` / `AccentLineBrush`，悬停 `AccentChipBrush`，按下 `AccentLineBrush`；
   - `BarStatCapsuleWarning`：`WarningSoftBrush` / `WarningLineBrush`，悬停/按下 `WarningLineBrush`；
   - `BarStatCapsuleDanger`：`DangerSoftBrush` / `DangerLineBrush`，悬停/按下 `DangerLineBrush`。
3. 按钮套用：
   - `VAllStat` → `BarStatButton`；
   - `VOpenStat` → `BarStatCapsuleAccent`；
   - `VOverdueStat` → `BarStatCapsuleWarning`；
   - `VUrgentStat` → `BarStatCapsuleDanger`。
4. 删除统计之间的三条 22px 分隔线（任务—未完成、未完成—逾期、逾期—紧急）；保留统计组与下方泳道、图钉之间的分隔线。
5. 横向边条的 `BarStatPill*` 样式保持不动。

## 五、验收

1. 右侧停靠：四个统计均为胶囊，颜色依次为中性、蓝、橙、红，尺寸一致。
2. 左侧停靠同样生效；靠屏幕一侧的边条外角仍为直角，不出现双圆角。
3. 悬停统计有浅底反馈；点击分别弹出全部/未完成/逾期/紧急任务浮层；悬停预览正常。
4. 顶部/底部横向边条的统计胶囊外观不变。
5. 竖向胶囊长度仍按内容自适应，不超出屏幕；拖拽边条吸附行为不变。
6. Release 构建 0 警告 0 错误，全部测试通过。
