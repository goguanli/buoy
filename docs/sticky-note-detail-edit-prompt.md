# 桌面便签：详情区自适应 + 内联简单编辑（开发提示词）

## 现象
- 桌面便签的「详情内容框」里只有一段截断的摘要文字（90 字），便签拉大后框仍是原高度，下方留大片空白。
- 这个框是只读 TextBlock，无法直接在便签里补充或修改详情，只能点「详情」打开完整任务详情窗口。
- 用户期望：框随便签大小伸缩；保留简单的直接编辑能力。

## 根因
1. `StickyNoteWindow.xaml` 第 4 行容器是 `Height="*"`，但内部 Grid 设了 `VerticalAlignment="Top"`，子行均为 `Auto`，详情 Border 又固定 `MaxHeight="64"`，内容按文本高度收缩，多余空间不会分配给它。
2. 详情区用 `TextBlock` 绑定 `DetailPreview`（`RichTextDocument.PreviewText` 截断 90 字），没有编辑控件，也没有从便签写回 `tasks.note` 的通道。

## 目标
- 详情框占用便签中除标题/进度/底栏外的全部剩余高度，缩大便签时文字区域随之变化，可滚动查看长内容。
- 框内可直接编辑任务详情（纯文本输入、换行、复制粘贴、撤销），图片/表格随富文本原样显示，不因编辑丢失。
- 沿用项目保存约定：失焦、收回、关闭、点「详情」前自动保存，不弹未保存确认；空内容保存为空。
- 不改变便签宽度/拖动/贴边/完成/进展等既有行为，不新增设置项。

## 具体改动
1. 数据层：`BoardRepository.UpdateTaskNote(taskId, note)` 仅更新 `tasks.note` 与 `updated_at`；`BoardViewModel.UpdateTaskNote` 写库后 `Reload()`。
2. `StickyTaskViewModel`：暴露原始 `Note`，移除截断摘要 `DetailPreview / HasDetailPreview`。
3. `StickyNoteWindow.xaml`：详情 Border 去掉 `MaxHeight` 与可见性绑定，改为 `Row 0 = *`；内部换成透明底、无边框的 `RichTextBox`（自动滚动），下方叠占位文字「写点详情…」；记进展面板仍在详情区下方 `Auto`。
4. `StickyNoteWindow.xaml.cs`：
   - 载入：按 `buoy:xaml:` / RTF / 纯文本三种格式加载到 RichTextBox，加载期间屏蔽脏标记；段落间距收紧为 0,0,0,2。
   - 保存：用 `RichTextDocument.Signature` 判断是否有改动；空文档写 null；失焦、失活、收回、关闭、打开任务详情前调用保存。
   - 激活：沿用「记进展」输入框的方式，点击详情框时清除 `WS_EX_NOACTIVATE` 并聚焦，把光标放到点击位置。
   - 刷新：看板刷新时若光标仍在详情框内则不重载文档，避免打断输入。
5. 下线 `RichTextDocument.PreviewText` 及其测试（摘要功能被内联编辑取代）。

## 验收
- 便签默认尺寸下显示占位/内容；纵向拉大便签，详情框同步变高并可滚动。
- 点击详情框可直接输入、换行、粘贴；失焦后写回数据库，重启应用仍保留。
- 含图片/表格的富文本打开便签后正常显示，编辑文字保存后图片/表格仍在。
- 点「详情」打开的完整编辑器内容与便签编辑结果一致。
- 「＋ 进展」展开/收起、完成、收回、拖动、贴边行为不变。
