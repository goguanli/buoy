# 小浮标安装版说明

自 2026-11-22 起，小浮标改为 **Windows 安装版** 交付，不再提供绿色版。

## 交付物

| 文件 | 说明 |
| --- | --- |
| `artifacts\installer\Buoy-1.0.0-win-x64-setup.exe` | Windows 安装包（约 52 MB，内置 .NET 10 运行时） |
| `artifacts\publish\win-x64\` | 自包含发布目录（内置 .NET 10 运行时），安装包内容来源 |
| `artifacts\installer\Buoy-1.0.0-win-x64-framework-setup.exe` | 轻量安装包（约 3 MB，框架依赖版，需预装 .NET 10 桌面运行时） |
| `artifacts\publish\win-x64-framework\` | 框架依赖发布目录（约 3.2 MB），轻量安装包内容来源 |

安装包为 **自包含版本**，目标机无需预装 .NET 运行时。安装后程序目录约占用 174 MB。

轻量版为 **框架依赖版本**，目标机需安装 .NET 10 桌面运行时（x64，`Microsoft.WindowsDesktop.App 10.x`）；安装器会检测，未安装时提示并给出下载地址，安装后程序目录约占用 4 MB。

当前安装包未做代码签名，从网络分发到其他电脑时 Windows SmartScreen 可能提示「未知发布者」；正式对外分发建议购买代码签名证书后对 setup 与 Buoy.exe 签名。

## 环境要求

- Windows 10 x64（1607 及以上）或 Windows 11 x64
- 安装为当前用户，无需管理员权限
- 轻量版额外要求：.NET 10 桌面运行时（x64）。安装器会读取
  `HKLM/HKCU\SOFTWARE[\WOW6432Node]\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App`
  下的版本项，未检测到 10.x 时提示并打开官方下载页

## 安装行为

- 安装目录：`%LOCALAPPDATA%\Programs\Buoy`
- 开始菜单：`小浮标` 快捷方式（始终创建）
- 桌面快捷方式：可选，默认不勾选
- 开机自动启动：可选，默认不勾选；写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Buoy`
- 用户数据：保存在安装目录下的 `data\buoy.db`（照片、插件、插件数据、缓存、日志也都在该 `data` 目录内），跟随安装目录；旧版 `%APPDATA%\Buoy` 中的数据在新版首次启动时整份搬迁到 `data`（程序目录不可写时继续使用 `%APPDATA%\Buoy`）
- 内置插件：牛马选餐、牛马树洞、截图随安装包安装到 `{app}\plugins\<id>`，升级时一并更新
- 自定义插件：仍可放到 `<安装目录>\data\plugins\<id>`；与内置插件同 id 时按版本比较，用户副本版本不低于内置版本才覆盖，旧版本用户副本会被内置新版取代
- 插件数据：保存在 `<安装目录>\data\plugin-data\<id>`，升级不丢失
- 升级：应用内「设置 › 关于 › 检查更新」或直接运行任意位置的安装包，都以同一 AppId 原地覆盖，保留数据；已有的开机自启项会自动改指向新安装位置
- 卸载：删除程序文件、开始菜单/桌面快捷方式、开机自启项；**不删除**安装目录下 `data` 中的用户数据（未搬迁的旧版 `%APPDATA%\Buoy` 同样不删）

静默安装/卸载（供脚本使用）：

```bat
set SETUP=artifacts\installer\Buoy-1.0.0-win-x64-setup.exe
"%SETUP%" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-

rem 需要桌面快捷方式与开机自启时：
rem "%SETUP%" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /TASKS=desktopicon,autostart

rem 卸载：
"%LOCALAPPDATA%\Programs\Buoy\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

## 应用内更新

应用启动约 2 秒后会静默检查一次更新清单：发现比当前版本更高、且未被跳过的新版本时弹出主题化提醒，可选择「立即更新」「稍后提醒」或「跳过此版本」。跳过只针对当前版本（保存在本机设置 `update.skipped-version`），出现更高版本时仍会提醒；启动检测失败或已是最新版本时不打扰，设置页的手动「检查更新」始终可用。

清单读取按 `https://gitee.com/goguanli/buoy/raw/master/update/latest.json`、`https://raw.githubusercontent.com/goguanli/buoy/master/update/latest.json` 顺序尝试，任一源成功即停止。下载时按清单里的 `url`、`mirrors` 顺序依次尝试安装包到 `%TEMP%\Buoy-update`，每个源下载后都会校验 SHA-256，某源失败或校验不符会自动切换到下一个源，全部失败才报错。校验通过后静默调起安装器（`/VERYSILENT /CLOSEAPPLICATIONS /RELAUNCH=1`），装完自动重启。失败只提示，不会改动当前版本；安装前会把数据库备份到 `<数据目录>\backups\pre-update-<时间>`。

`update/latest.json` 示例：

```json
{
    "version":  "1.0.0",
    "url":  "https://gitee.com/goguanli/buoy/releases/download/v1.0.0/Buoy-1.0.0-win-x64-setup.exe",
    "mirrors":  [
        "https://github.com/goguanli/buoy/releases/download/v1.0.0/Buoy-1.0.0-win-x64-setup.exe"
    ],
    "sha256":  "<64 位十六进制 SHA-256>",
    "notes":  ""
}
```

- `url`：主下载源（Gitee Releases），旧版客户端只识别该字段，必须保留。
- `mirrors`：备用下载源数组（GitHub Releases），当前客户端按顺序回退；只接受 HTTPS（或本机回环 HTTP），无效条目会被忽略。

发布新版本：

1. `build\publish.ps1` 生成安装包和 `artifacts\update\latest.json`（版本、Gitee 主源、GitHub 备用源、SHA-256）。
2. 把安装包上传到 Gitee Releases 与 GitHub Releases，tag 都用 `v<版本>`（与清单里的下载地址一致）；只发布一个源时另一个源下载会失败并自动回退到可用源。
3. 把 `artifacts\update\latest.json` 复制为仓库 `update/latest.json` 并推送。
4. 仓库需设为公开，应用才能匿名读取 raw 清单和 Release 附件。

清单地址固定在 `UpdateService.ManifestUrls`（Gitee raw 主源、GitHub raw 备用源）。只升不降，版本号无效或校验值不符会直接拒绝。

## 远程内容与在线插件目录

客户端在启动时、每 12 小时以及点击插件页「刷新目录」时读取仓库里的两个静态 JSON，地址统一由 `RemoteResources.RawBase` 决定（当前为 `https://gitee.com/goguanli/buoy/raw/master/`）。仓库必须公开、raw 文件可被匿名访问；换 GitHub / GitLab 托管时只改 `RemoteResources.RawBase`，并同步 `update/plugins.json` 里的插件与图标直链。读取失败时继续显示 `<安装目录>\data\cache\` 里的上次结果；内容缺失或非法时回退内置默认。

`update/content.json`（改完推送即生效，无需发版）：

- `ticker`：看板底部滚动条文案，字符串数组，最多 20 条、每条 160 字；留空则用内置文案（右上角「?」操作提示为固定内置内容，不受此项影响）
- `about.name` / `tagline` / `description` / `extra`：设置页「关于」的名称、副标题、描述与附加说明（最长 40 / 80 / 200 / 200 字；空值回退默认）
- `about.feedbackLabel` / `feedbackEmail`：反馈邮箱标签与地址；`feedbackEmail` 留空字符串可隐藏反馈行
- 版本号仍读取程序集版本，不由此文件控制

`update/plugins.json` 声明可在线安装的插件，客户端只拉目录与图标，**不会自动下载或安装插件包**：

```json
{
  "plugins": [
    {
      "id": "wordpdf",
      "title": "Word 转 PDF",
      "version": "1.0.0",
      "description": "说明文字",
      "glyph": "转PDF",
      "kind": "interactive",
      "iconUrl": "https://example.com/plugins/wordpdf.png",
      "downloadUrl": "https://example.com/plugins/wordpdf-1.0.0.zip",
      "sha256": "<64 位十六进制 SHA-256>"
    }
  ]
}
```

- `id`：字母或数字开头，最长 40，仅限字母、数字、`.`、`_`、`-`，且不能与内置插件 id 冲突（同 id 用户副本版本不低于内置版本才覆盖）
- `version`：数字版本号（如 `1.2.0`，可带 `v` 前缀），大于已安装版本时插件页与侧栏显示更新提示
- `kind`：`interactive`（交互插件，默认）或 `standalone`（独立工具）
- `iconUrl`、`downloadUrl`：仅允许 HTTPS（或本机回环 HTTP）；ZIP 包不超过 32 MB，图标不超过 512 KB
- `sha256`：ZIP 包校验值，不符会拒绝安装；单条字段非法只跳过该条

安装 / 更新流程：用户点击「安装 / 更新」后才下载 ZIP，校验 SHA-256，解压到 `<安装目录>\data\plugin-staging` 并校验 `plugin.json` 的 id、版本、kind 与入口，再替换到 `<安装目录>\data\plugins\<id>`；更新运行中的插件会先卸载，文件被占用时排到 `<安装目录>\data\plugin-pending\<id>`，下次启动自动生效。缓存与图标位于 `<安装目录>\data\cache\` 和 `<安装目录>\data\plugin-icons\`。

发布新插件：把插件构建目录（内含 `plugin.json` 与入口程序集，放在 ZIP 根目录或单层文件夹内均可）压成 ZIP，计算 SHA-256，上传 ZIP 与图标到可匿名访问的 HTTPS 地址，再把条目写入 `update/plugins.json` 并推送仓库即可。

## 构建

前置：

- .NET 10 SDK（本机固定使用 `C:\Program Files\dotnet\dotnet.exe`）
- Inno Setup 6（`ISCC.exe`）。本机安装方式：

```powershell
winget install --id JRSoftware.InnoSetup -e --scope user
```

一条命令完成自包含发布 + 安装包编译：

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

构建轻量版（框架依赖，不含 .NET 运行时）：

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1 -FrameworkDependent
```

脚本会：

1. 以 `win-x64`、`--self-contained true`、`PublishSingleFile=false` 发布到 `artifacts\publish\win-x64`
2. 校验输出中包含 `hostfxr.dll`、`hostpolicy.dll`、`coreclr.dll` 等运行时文件
3. 构建 `samples` 下的示例插件，按各自 `plugin.json` 的 `id` 复制到 `artifacts\publish\win-x64\plugins\<id>`
4. 读取 `Buoy.App.csproj` 的 `Version`，调用 ISCC 生成
   `artifacts\installer\Buoy-<版本>-win-x64-setup.exe`

只发布、不编译安装包：`build\publish.ps1 -SkipInstaller`。

轻量版的发布目录为 `artifacts\publish\win-x64-framework`，安装包为
`artifacts\installer\Buoy-<版本>-win-x64-framework-setup.exe`。发布时脚本会校验
`Buoy.runtimeconfig.json` 存在且不含 `hostfxr.dll`、`coreclr.dll` 等运行时文件。
两种安装包使用同一 AppId，可互相覆盖升级，用户数据不受影响。

相关文件：

- [installer/Buoy.iss](../installer/Buoy.iss)：安装包脚本（安装路径、快捷方式、自启、运行时检测、卸载清理）
- [installer/Languages/ChineseSimplified.isl](../installer/Languages/ChineseSimplified.isl)：Inno Setup 简体中文语言文件（来自 Inno Setup 官方翻译）
- [build/publish.ps1](../build/publish.ps1)：发布与打包脚本
- `src\Buoy.App\Assets\Buoy.ico`：程序图标（安装包、快捷方式、卸载列表共用）

## 验收记录（2026-11-22）

- 构建：`dotnet build` 0 警告 0 错误；`dotnet test` 34/34 通过
- 发布产物 11 个文件，无 .NET 运行时文件，`Buoy.runtimeconfig.json` 为框架依赖模式
- 安装：静默安装成功，安装目录、开始菜单、桌面快捷方式、卸载项、开机自启均正确
- 启动：从安装目录启动成功，用户数据正常读取
- 升级迁移：已有自启项 `C:\Old\Buoy.exe` 在安装后自动改为安装目录中的 `Buoy.exe`
- 卸载：程序目录、快捷方式、卸载项、自启项全部清理
- 数据：安装/卸载前后 `%APPDATA%\Buoy\buoy.db` SHA256 不变
## 验收记录（2026-12-12，框架依赖版）

- 构建：Release 0 警告 0 错误；测试 97/97 通过
- 发布：`artifacts\publish\win-x64-framework` 约 3.2 MB，不含 `hostfxr.dll`、`coreclr.dll` 等运行时文件，`Buoy.runtimeconfig.json` 依赖 `Microsoft.WindowsDesktop.App 10.0.0`
- 安装包：`Buoy-0.8.0-win-x64-framework-setup.exe` 约 3.1 MB
- 运行时检测：本机 .NET 10.0.13 被正确识别（版本项位于 WOW6432Node），静默安装退出码 0
- 启动：安装后启动，进程从 `C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.0.13` 加载运行时，边条窗口正常创建（58×425）
- 卸载：静默卸载退出码 0，安装目录清空；真实库已从备份还原，任务、附件与边条位置与测试前一致
