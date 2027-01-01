[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$AppDir = (Join-Path $env:LOCALAPPDATA "Programs\Buoy"),
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$dotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
}

$pluginsRoot = Join-Path $AppDir "data\plugins"
$artifacts = Join-Path $root "artifacts\plugins"
$projects = @(
    "Buoy.Sample.Meal",
    "Buoy.Sample.TreeHole",
    "Buoy.Sample.Shot"
)

if ($Uninstall) {
    foreach ($name in $projects) {
        $manifestPath = Join-Path $artifacts ("{0}\plugin.json" -f $name)
        if (-not (Test-Path $manifestPath)) { continue }
        $id = (Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json).id
        $dest = Join-Path $pluginsRoot $id
        if (Test-Path $dest) {
            Remove-Item $dest -Recurse -Force
            Write-Host ("Removed plugin {0}" -f $id) -ForegroundColor Yellow
        }
    }
    exit 0
}

New-Item -ItemType Directory -Path $pluginsRoot -Force | Out-Null

foreach ($name in $projects) {
    $project = Join-Path $root ("samples\{0}\{0}.csproj" -f $name)
    $out = Join-Path $artifacts $name
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }

    & $dotnet build $project -c $Configuration -o $out
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for $name" }

    $manifest = Get-Content (Join-Path $out "plugin.json") -Raw -Encoding UTF8 | ConvertFrom-Json
    $dest = Join-Path $pluginsRoot $manifest.id
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    Copy-Item (Join-Path $out "*") $dest -Recurse -Force
    Write-Host ("Installed plugin {0} -> {1}" -f $manifest.id, $dest) -ForegroundColor Green
}

Write-Host "Restart Buoy to load the plugins." -ForegroundColor Cyan