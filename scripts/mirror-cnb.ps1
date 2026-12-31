# Requires PowerShell 7. Use -Preview with an existing download directory for offline checks.
param(
    [Parameter(Mandatory)][string]$WorkDir,
    [switch]$Preview
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot
[xml]$project = Get-Content "$root/src/WfToolbox.App/WfToolbox.App.csproj" -Raw
$repo = ($project.Project.ItemGroup.AssemblyMetadata | Where-Object Include -eq CnbRepository).Value
if ($repo -cnotmatch '^[a-zA-Z0-9_-][a-zA-Z0-9_.-]*(/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*)+$' -or !$repo) {
    throw 'Set CnbRepository in WfToolbox.App.csproj to the public CNB repository path.'
}
$github = 'https://github.com/KaiGe-Martin/WfToolbox'
$cnb = "https://cnb.cool/$repo"
$api = "https://api.cnb.cool/$repo/-/releases"
$work = [IO.Directory]::CreateDirectory($WorkDir).FullName
$homeDir = Join-Path $work 'homepage'

function Get-PublicFile($url, $path) {
    Invoke-WebRequest -Uri $url -OutFile $path -MaximumRetryCount 2 -RetryIntervalSec 3 -TimeoutSec 300
}

# Fetch only the current signed release. Never package files from a local app directory.
$manifest = Join-Path $work 'update.json'
if (!$Preview) { Get-PublicFile "$github/releases/latest/download/update.json" $manifest }
$envelope = Get-Content $manifest -Raw | ConvertFrom-Json
$payload = [Convert]::FromBase64String($envelope.Payload)
$keySource = Get-Content "$root/src/WfToolbox.App/Services/UpdatePackage.cs" -Raw
$publicKey = [regex]::Match($keySource, 'const string PublicKey = "([^"]+)"').Groups[1].Value
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $key.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($publicKey), [ref]$null)
    if (!$key.VerifyData($payload, [Convert]::FromBase64String($envelope.Signature), [Security.Cryptography.HashAlgorithmName]::SHA256)) {
        throw 'Invalid GitHub update signature'
    }
} finally { $key.Dispose() }
$info = [Text.Encoding]::UTF8.GetString($payload) | ConvertFrom-Json
if ($info.Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
$tag = "v$($info.Version)"
$lite = "WfToolbox_$tag.zip"
$full = "WfToolbox_$($tag)_win-x64_standalone.zip"
$files = [ordered]@{ $lite = $info.Lite; $full = $info.Standalone; 'update.json' = (Get-FileHash $manifest).Hash }
foreach ($name in @($lite, $full)) {
    $path = Join-Path $work $name
    if (!$Preview) { Get-PublicFile "$github/releases/download/$tag/$name" $path }
    if ((Get-FileHash $path).Hash -ne $files[$name]) { throw "Hash mismatch for $name" }
    $archive = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName.Replace('\','/') -match '(^|/)(config|logs?|cache|\.git|\.wf-[^/]*|AGENTS\.md|settings\.json|farming_goals\.json)(/|$)|\.(ahk|log|pfx|dat)$') {
                throw "Unexpected content in $name"
            }
        }
    } finally { $archive.Dispose() }
}
$downloads = "$cnb/-/releases/download/$tag"
$readme = @"
# WfToolbox · 星际战甲工作台

国际服简中 · Windows 10 / 11 x64 · 免费开源

在这里下载 **$tag**。两个版本与 [GitHub 正式版]($github/releases/tag/$tag) 的文件完全一致，任选一个即可。

| 国内下载 | 适合谁 |
| --- | --- |
| [**下载独立版** · $([math]::Round((Get-Item "$work/$full").Length / 1MB)) MB]($downloads/$full) | 第一次使用推荐，内置运行环境 |
| [下载轻量版 · $([math]::Round((Get-Item "$work/$lite").Length / 1MB)) MB]($downloads/$lite) | 已安装 [.NET 8 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0) |

**首次使用**　完整解压到可写的独立文件夹，运行 WfToolbox.exe。

**手动升级**　先从托盘退出旧版，备份原目录的 config 文件夹。下载相同类型的版本，解压覆盖原目录，保留 config 文件夹。

## $tag 更新内容

$($info.Notes)

## 常用功能

- **任务与日程**　查看每日突击、周常进度和仲裁排期，关注想刷的入侵奖励。
- **遗物与交易**　开核桃时对照白金价格、杜卡德和已有数量，查行情、管理挂单。
- **段位精通与规划**　收藏装备，追踪 MOD、赋能和材料缺口，查看获取途径。
- **紫卡分析、配装库和 Wiki百科**　对比洗卡结果，查配装和掉落。

![任务总览示例](weekly.png)

[历史版本]($cnb/-/releases) · [使用说明]($github#readme) · [对应版本源码]($github/tree/$tag) · [反馈问题]($github/issues)
"@

function Write-Homepage {
    [IO.Directory]::CreateDirectory($homeDir) | Out-Null
    Set-Content "$homeDir/README.md" $readme -Encoding utf8NoBOM
    Copy-Item -LiteralPath "$root/docs/screens/weekly.png" -Destination "$homeDir/weekly.png"
}
if ($Preview) {
    Write-Homepage
    Write-Output "Verified $tag and generated local preview. No remote writes."
    return
}

if (!$env:CNB_TOKEN) { throw 'Missing GitHub Actions secret CNB_TOKEN' }
$auth = @{ Authorization = "Bearer $env:CNB_TOKEN"; Accept = 'application/vnd.cnb.api+json' }
function Invoke-CnbApi($method, $url, $data = $null) {
    $uri = [uri]::new([uri]"$api/", [string]$url)
    if (!$uri.AbsoluteUri.StartsWith("$api/", [StringComparison]::OrdinalIgnoreCase) -and $uri.AbsoluteUri -ne $api) {
        throw 'Invalid CNB API URL'
    }
    $options = @{ Headers = $auth; Method = $method; Uri = $uri; MaximumRedirection = 0; TimeoutSec = 60 }
    if ($null -ne $data) {
        $options.ContentType = 'application/json; charset=utf-8'
        $options.Body = $data | ConvertTo-Json -Compress
    }
    try { Invoke-RestMethod @options }
    catch {
        if ($method -eq 'GET' -and $_.Exception.Response.StatusCode -eq 404) { return $null }
        throw
    }
}
function Invoke-MirrorGit {
    & git @args
    if ($LASTEXITCODE) { throw 'CNB Git command failed' }
}
function Publish-Homepage {
    Invoke-MirrorGit -C $homeDir add -- README.md weekly.png
    git -C $homeDir diff --cached --quiet
    if ($LASTEXITCODE -eq 0) { return }
    Invoke-MirrorGit -C $homeDir -c user.name=WfToolbox -c user.email=41898282+github-actions[bot]@users.noreply.github.com commit -m "WfToolbox $tag"
    $basic = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("cnb:$env:CNB_TOKEN"))
    if ($env:GITHUB_ACTIONS) { Write-Output "::add-mask::$basic" }
    $env:CNB_HTTP_HEADER = "Authorization: Basic $basic"
    try {
        Invoke-MirrorGit --config-env=http.https://cnb.cool/.extraHeader=CNB_HTTP_HEADER -C $homeDir push origin HEAD:refs/heads/main
    } finally { Remove-Item Env:CNB_HTTP_HEADER }
}

# A new empty mirror needs an initial commit before CNB can create a release tag.
Invoke-MirrorGit clone --depth 1 --no-tags $cnb $homeDir
git -C $homeDir rev-parse --verify --quiet HEAD | Out-Null
if ($LASTEXITCODE) {
    Invoke-MirrorGit -C $homeDir symbolic-ref HEAD refs/heads/main
    Write-Homepage
    Set-Content "$homeDir/README.md" "# WfToolbox · 星际战甲工作台`n`n[GitHub 正式版]($github/releases/latest)" -Encoding utf8NoBOM
    Publish-Homepage
} elseif ((git -C $homeDir branch --show-current) -ne 'main') { throw 'Expected main as the CNB default branch' }

$latest = Invoke-CnbApi GET "$api/latest"
if ($latest -and [version]($latest.tag_name.TrimStart('v')) -gt [version]$info.Version) { throw 'Refusing to downgrade CNB' }
$release = Invoke-CnbApi GET "$api/tags/$tag"
if (!$release) {
    $release = Invoke-CnbApi POST $api @{
        tag_name = $tag; target_commitish = 'main'; name = "WfToolbox $tag"
        body = $info.Notes; draft = $true; make_latest = 'false'
    }
}
if (!$release.id) { throw 'Missing CNB release id' }
$endpoint = "$api/$($release.id)"
if ($release.draft) {
    foreach ($name in $files.Keys) {
        $path = Join-Path $work $name
        $upload = Invoke-CnbApi POST "$endpoint/asset-upload-url" @{
            asset_name = $name; size = (Get-Item $path).Length; overwrite = $true; ttl = 0
        }
        if (([uri]$upload.upload_url).Scheme -ne 'https') { throw 'Invalid upload URL' }
        Invoke-WebRequest -Uri $upload.upload_url -Method Put -InFile $path -ContentType 'application/octet-stream' -TimeoutSec 300 | Out-Null
        Invoke-CnbApi POST $upload.verify_url | Out-Null
        Write-Output "Uploaded $name"
    }
    Invoke-CnbApi PATCH $endpoint @{ draft = $false; make_latest = 'true' } | Out-Null
}

# Confirm what an unsigned-in client actually receives before linking it on the homepage.
foreach ($name in $files.Keys) {
    $check = Join-Path $work "verify-$name"
    Get-PublicFile "$downloads/$name" $check
    if ((Get-FileHash $check).Hash -ne $files[$name]) { throw "CNB download mismatch for $name" }
}
Get-PublicFile "$cnb/-/releases/latest/download/update.json" "$work/latest.json"
if ((Get-FileHash "$work/latest.json").Hash -ne $files['update.json']) { throw 'CNB latest manifest mismatch' }
Write-Homepage
Publish-Homepage
Write-Output "Verified $tag on $cnb"
