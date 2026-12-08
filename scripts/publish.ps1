$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $Root
$env:Path = "C:\Program Files\dotnet;$env:Path"
$project = Join-Path $Root "src\WfToolbox.App\WfToolbox.App.csproj"

Write-Host "[1/3] Release 构建与测试"
dotnet test "$Root\WfToolbox.sln" -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "构建或测试失败，已停止发布。" }

[xml]$csproj = Get-Content -LiteralPath $project -Raw
$ver = $csproj.Project.PropertyGroup.Version | Select-Object -First 1
$releases = [IO.Path]::GetFullPath((Join-Path $Root "releases"))
$stage = Join-Path $releases (".publish-" + [guid]::NewGuid().ToString("N"))
$package = Join-Path $stage "package"
$archive = Join-Path $releases "archive"
$zipName = "WfToolbox_v$ver.zip"

# 仅清理本次工作目录或已被新版替代的发布目录。
function Remove-ReleaseDirectory([string]$dir) {
    $resolved = (Resolve-Path -LiteralPath $dir).Path
    if ((Split-Path -Parent $resolved) -ne $releases -or
        ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "发布目录校验失败：$resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

New-Item -ItemType Directory -Path $package -Force | Out-Null
try {
    Write-Host "[2/3] 生成并检查 v$ver"
    dotnet publish $project -c Release --no-build -o $package --nologo
    if ($LASTEXITCODE -ne 0) { throw "生成发布文件失败。" }
    $actual = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $package "WfToolbox.dll")).Version
    if ($actual.ToString(3) -ne $ver -or !(Test-Path "$package\WfToolbox.exe")) {
        throw "发布文件与目标版本 $ver 不符。"
    }
    Compress-Archive -Path "$package\*" -DestinationPath (Join-Path $stage $zipName)
    New-Item -ItemType Directory -Path $archive -Force | Out-Null

    $current = Join-Path $releases "current"
    $pending = Join-Path $releases "pending_update"
    $running = Get-Process WfToolbox -ErrorAction SilentlyContinue | Where-Object {
        !$_.Path -or $_.Path -eq (Join-Path $current "WfToolbox.exe")
    }
    $target = if ($running) { $pending } else { $current }
    # 失败时保留上次可启动的包；移动范围限于本副本 releases 内。
    $previous = Join-Path $stage "previous"
    if (Test-Path -LiteralPath $target) {
        if ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "发布目标为链接，已停止。"
        }
        [IO.Directory]::Move($target, $previous)
    }
    try {
        [IO.Directory]::Move($package, $target)
    } catch {
        if (Test-Path -LiteralPath $previous) { [IO.Directory]::Move($previous, $target) }
        throw
    }
    Copy-Item -LiteralPath (Join-Path $stage $zipName) -Destination (Join-Path $archive $zipName) -Force
    if ($target -eq $current -and (Test-Path -LiteralPath $pending)) { Remove-ReleaseDirectory $pending }
    Write-Host "[3/3] v$ver 已发布到 $target"
} finally {
    # 如果回滚本身失败，保留备份供恢复。
    if (!(Test-Path "$stage\previous") -or ($target -and (Test-Path -LiteralPath $target))) {
        Remove-ReleaseDirectory $stage
    }
}
