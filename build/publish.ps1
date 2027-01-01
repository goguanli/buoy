[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [switch]$SkipInstaller,
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$dotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
}

$project = Join-Path $root "src\Buoy.App\Buoy.App.csproj"
[xml]$projectXml = Get-Content $project
$version = ($projectXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { $version = "1.1.0" }

$publishDir = if ($FrameworkDependent) {
    Join-Path $root "artifacts\publish\win-x64-framework"
} else {
    Join-Path $root "artifacts\publish\win-x64"
}
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

if ($FrameworkDependent) {
    Write-Host "Publishing framework-dependent build (requires .NET 10 Desktop Runtime)..." -ForegroundColor Cyan
    & $dotnet publish $project `
        -c $Configuration `
        -r win-x64 `
        --self-contained false `
        -p:PublishSingleFile=false `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    if (-not (Test-Path (Join-Path $publishDir "Buoy.runtimeconfig.json"))) {
        throw "Publish output is missing Buoy.runtimeconfig.json; expected a framework-dependent build."
    }
    foreach ($runtimeFile in @("hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "System.Private.CoreLib.dll")) {
        if (Test-Path (Join-Path $publishDir $runtimeFile)) {
            throw "Framework-dependent publish unexpectedly contains $runtimeFile."
        }
    }
} else {
    Write-Host "Publishing self-contained build (bundled .NET runtime)..." -ForegroundColor Cyan
    & $dotnet publish $project `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=false `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    foreach ($runtimeFile in @("hostfxr.dll", "hostpolicy.dll", "coreclr.dll", "System.Private.CoreLib.dll")) {
        if (-not (Test-Path (Join-Path $publishDir $runtimeFile))) {
            throw "Publish output is missing $runtimeFile; expected a self-contained build."
        }
    }
}

# 内置示例插件：独立构建后放进 publish\plugins\<id>，随安装包一起分发。
# 运行时 PluginHost 会优先加载安装目录下的插件，用户目录中的旧版本副本不会覆盖新版本。
$pluginProjects = @(
    @{ Name = "Buoy.Sample.Meal"; Project = "samples\Buoy.Sample.Meal\Buoy.Sample.Meal.csproj" },
    @{ Name = "Buoy.Sample.TreeHole"; Project = "samples\Buoy.Sample.TreeHole\Buoy.Sample.TreeHole.csproj" },
    @{ Name = "Buoy.Sample.Shot"; Project = "samples\Buoy.Sample.Shot\Buoy.Sample.Shot.csproj" }
)
$pluginStage = Join-Path $root "artifacts\plugins"
if (Test-Path $pluginStage) { Remove-Item $pluginStage -Recurse -Force }

foreach ($plugin in $pluginProjects) {
    $stage = Join-Path $pluginStage $plugin.Name
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    Write-Host ("Building plugin {0}..." -f $plugin.Name) -ForegroundColor Cyan
    & $dotnet build (Join-Path $root $plugin.Project) `
        -c $Configuration `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $stage
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $($plugin.Name)" }

    $manifestPath = Join-Path $stage "plugin.json"
    if (-not (Test-Path $manifestPath)) { throw "Plugin $($plugin.Name) did not produce plugin.json" }
    $manifest = [IO.File]::ReadAllText($manifestPath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    if (-not $manifest.id) { throw "Plugin $($plugin.Name) manifest is missing id" }

    $target = Join-Path $publishDir ("plugins\{0}" -f $manifest.id)
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    Get-ChildItem $stage -File |
        Where-Object { $_.Extension -ne ".pdb" } |
        Copy-Item -Destination $target -Force
    Write-Host ("  -> plugins\{0} (v{1})" -f $manifest.id, $manifest.version) -ForegroundColor Green
}

$files = Get-ChildItem $publishDir -Recurse -File
$sizeMb = [Math]::Round((($files | Measure-Object Length -Sum).Sum / 1MB), 2)
Write-Host ("Published {0} files, {1} MB -> {2}" -f $files.Count, $sizeMb, $publishDir) -ForegroundColor Green

if ($SkipInstaller) { exit 0 }

$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
    (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { $iscc = $command.Source }
}
if (-not $iscc) {
    throw "ISCC.exe not found. Install Inno Setup 6 (winget install JRSoftware.InnoSetup) and retry."
}

Write-Host "Building installer..." -ForegroundColor Cyan
$isccArgs = @("/DAppVersion=$version")
if ($FrameworkDependent) {
    $isccArgs += "/DPublishDir=..\artifacts\publish\win-x64-framework"
    $isccArgs += "/DOutputSuffix=-framework"
    $isccArgs += "/DFrameworkDependent=1"
}
& $iscc @isccArgs (Join-Path $root "installer\Buoy.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with exit code $LASTEXITCODE" }

$suffix = if ($FrameworkDependent) { "-framework" } else { "" }
$setup = Join-Path $root ("artifacts\installer\Buoy-{0}-win-x64{1}-setup.exe" -f $version, $suffix)
if (-not (Test-Path $setup)) { throw "Installer was not produced at $setup" }
$setupInfo = Get-Item $setup
Write-Host ("Installer: {0} ({1} MB)" -f $setupInfo.FullName, [Math]::Round($setupInfo.Length / 1MB, 2)) -ForegroundColor Green

# 应用内更新清单：连同安装包一起发布，应用从仓库 raw 路径读取。
$updateDir = Join-Path $root "artifacts\update"
New-Item -ItemType Directory -Path $updateDir -Force | Out-Null
$giteeUrl = "https://gitee.com/goguanli/buoy/releases/download/v{0}/{1}" -f $version, $setupInfo.Name
$githubUrl = "https://github.com/goguanli/buoy/releases/download/v{0}/{1}" -f $version, $setupInfo.Name
$manifest = [ordered]@{
    version = $version
    url = $giteeUrl
    mirrors = @($githubUrl)
    sha256 = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
    notes = ""
}
$manifestPath = Join-Path $updateDir "latest.json"
[IO.File]::WriteAllText(
    $manifestPath,
    ($manifest | ConvertTo-Json),
    (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("Update manifest: {0}" -f $manifestPath) -ForegroundColor Green