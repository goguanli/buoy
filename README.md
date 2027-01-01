# 小浮标（Buoy）

小浮标是一款本地优先的 Windows 桌面工作台，以「桌面边条 + 泳道看板」为核心，把任务、进度、人物、物品和常用小工具收在一个轻量的桌面应用里。

## 界面预览

**泳道看板**：任务按泳道拖拽推进；卡片上直接看到负责人、优先级、进度和截止时间，紧急任务会在顶部横条置顶提醒。

![泳道看板](docs/screenshots/board.png)

**任务详情**：双击任务卡打开，可拆子任务、调进度、设优先级和负责人/截止时间；描述区支持表格、粘贴图片和文件附件。

![任务详情](docs/screenshots/task-detail.png)

**桌面便签**：把任务卡拖到桌面右侧即变便签，随手记进展、完成或收回，与看板实时同步。

![桌面便签](docs/screenshots/sticky-note.png)

**桌面边条**：收起主窗口后贴边悬浮，显示全部任务、未完成、逾期、紧急统计；按 `Alt + Space` 可随时呼出主界面。

![桌面边条](docs/screenshots/edge-bar.png)

**统计**：今日总进度、月度完成日历、近 7 天完成情况与分组进度。

![统计](docs/screenshots/stats.png)

**人物卡与物品柜**：负责人和参与人统一建档；物品按文件柜分类，存放位置、数量、状态一搜就知道。

| 人物卡 | 物品柜 |
| --- | --- |
| ![人物卡](docs/screenshots/persons.png) | ![物品柜](docs/screenshots/items.png) |

**插件**：内置「牛马选餐」「截图」「牛马树洞」三个示例插件，支持在线插件目录与第三方插件。

![插件](docs/screenshots/plugins.png)

## 主要功能

- **任务看板**：泳道式看板，支持主任务与子任务、进度、优先级、负责人、截止时间、附件与截图、筛选搜索、归档和桌面便签。
- **桌面边条**：贴边悬浮显示今日进度，可把泳道表头拖到边条固定为胶囊；按 `Alt + Space` 随时呼出主界面。
- **人物卡与物品柜**：记录常用人员信息，按文件柜分类整理物品。
- **统计与记录**：今日总进度、月度完成日历、任务汇总与操作记录。
- **插件**：内置「牛马选餐」「牛马树洞」「截图」三个示例插件，支持在线插件目录与第三方插件。

## 安装使用

从 [Gitee Releases](https://gitee.com/goguanli/buoy/releases) 或 [GitHub Releases](https://github.com/goguanli/buoy/releases) 下载 `Buoy-<版本>-win-x64-setup.exe` 并运行安装即可。安装包已内置 .NET 10 运行时，无需另行安装。

- 安装目录：`%LOCALAPPDATA%\Programs\Buoy`（安装时可改选其它磁盘，如 `D:\小浮标`）
- 用户数据：`<安装目录>\data\buoy.db`，跟随安装目录；旧版 `%APPDATA%\Buoy` 的数据首次启动会自动搬迁过来
- 环境要求：Windows 10 x64 / Windows 11 x64

## 从源码构建

需要 Windows 10/11 x64 与 .NET 10 SDK。

```powershell
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/Buoy.App/Buoy.App.csproj -c Release
```

生成发布目录与安装包（安装包构建需要 Inno Setup 6）：

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

- 默认输出自包含发布目录 `artifacts\publish\win-x64\` 与安装包 `artifacts\installer\Buoy-<版本>-win-x64-setup.exe`。
- 仅生成发布目录：追加 `-SkipInstaller`。
- 生成框架依赖的轻量版（目标机需预装 .NET 10 桌面运行时）：追加 `-FrameworkDependent`。

## 插件

- 内置插件位于程序目录的 `plugins\<插件 id>`，自定义插件可放到 `<安装目录>\data\plugins\<插件 id>`。
- 插件数据保存在 `<安装目录>\data\plugin-data\<插件 id>`。
- `samples\` 下包含示例插件源码，`src\Buoy.Plugins.Abstractions\` 定义了插件接口；运行 `build\install-plugins.ps1` 可把示例插件编译并安装到用户插件目录（`<安装目录>\data\plugins`，默认程序目录 `%LOCALAPPDATA%\Programs\Buoy`，用 `-AppDir` 可指定其它程序目录）。

## 数据与隐私

- 任务、进度、记录和设置默认保存在安装目录下的 `data\buoy.db`，照片、插件与插件数据也在 `data` 内，跟着安装目录走（装到非系统盘时重装系统不丢数据），核心功能离线可用，无需注册账号。
- 应用仅在检查更新、刷新插件目录或获取远程内容时访问网络。
- 卸载程序只删除程序文件，不会删除安装目录下 `data` 中的用户数据。

## 开源协议

本项目基于 [MIT License](LICENSE) 开源，版权归 goguanli 所有。

你可以自由地使用、复制、修改、合并、发布、分发、再许可和/或销售本软件，只需在所有副本或主要部分中保留原始版权声明和本许可声明。本软件按「原样」提供，不附带任何明示或暗示的担保。

完整条款见 [LICENSE](LICENSE)。
