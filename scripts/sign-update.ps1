param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
if (!$env:WF_UPDATE_SIGNING_KEY) { throw 'Missing WF_UPDATE_SIGNING_KEY' }
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $key.ImportPkcs8PrivateKey([Convert]::FromBase64String($env:WF_UPDATE_SIGNING_KEY), [ref]$null)
    $notes = ((Get-Content CHANGELOG.md -Raw -Encoding utf8) -split '(?m)^## ')[1].Trim()
    if (!$notes.StartsWith($Version + [Environment]::NewLine) -and !$notes.StartsWith("$Version`n")) { throw 'Check changelog version' }
    $data = [ordered]@{
        Version = $Version
        Notes = ($notes -split '\r?\n', 2)[1].Trim()
        Lite = (Get-FileHash "WfToolbox_v$Version.zip" -Algorithm SHA256).Hash
        Standalone = (Get-FileHash "WfToolbox_v${Version}_win-x64_standalone.zip" -Algorithm SHA256).Hash
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes(($data | ConvertTo-Json -Compress))
    $sig = $key.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256)
    @{ Payload = [Convert]::ToBase64String($bytes); Signature = [Convert]::ToBase64String($sig) } |
        ConvertTo-Json -Compress | Set-Content update.json -Encoding utf8NoBOM
} finally {
    $key.Dispose()
}
