[CmdletBinding()]
param(
    [string]$Source = "",
    [string]$Repo   = "",
    [string]$Token  = "",
    [switch]$Draft
)

# Publishes the built Artk Tools installer + latest.json as a GitHub Release,
# so the in-app updater (releases/latest/download/latest.json) picks it up.
# Token lookup order: -Token, ARTK_GITHUB_TOKEN, GITHUB_TOKEN, publish.json, prompt.

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

# 脚本位于 scripts\，仓库根目录在上一级
if ([string]::IsNullOrWhiteSpace($Source)) { $Source = Split-Path -Parent $PSScriptRoot }

$versionFile = Join-Path $Source "dist\version.txt"
$setupPath   = Join-Path $Source "dist\release\ArtkTools-win-Setup.exe"
$manifest    = Join-Path $Source "website\latest.json"
$configPath  = Join-Path $Source "publish.json"

if (-not (Test-Path -LiteralPath $versionFile)) { throw "Missing dist\version.txt - run the build first." }
if (-not (Test-Path -LiteralPath $setupPath))   { throw "Missing dist\release\ArtkTools-win-Setup.exe - run the build first." }
if (-not (Test-Path -LiteralPath $manifest))    { throw "Missing website\latest.json - run the build first." }

$version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
$tag = "v$version"

$savedRepo = ""
$savedToken = ""
if (Test-Path -LiteralPath $configPath) {
    try {
        $saved = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
        if ($saved.repo)  { $savedRepo = [string]$saved.repo }
        if ($saved.token) { $savedToken = [string]$saved.token }
    } catch {
        Write-Host "WARN  publish.json is not valid JSON, ignoring it." -ForegroundColor Yellow
    }
}

if ([string]::IsNullOrWhiteSpace($Repo))  { $Repo = $savedRepo }
if ([string]::IsNullOrWhiteSpace($Repo))  { $Repo = "Artk017/artk-data" }
$Repo = $Repo.Trim().Trim("/")

if ([string]::IsNullOrWhiteSpace($Token)) { $Token = $env:ARTK_GITHUB_TOKEN }
if ([string]::IsNullOrWhiteSpace($Token)) { $Token = $env:GITHUB_TOKEN }
if ([string]::IsNullOrWhiteSpace($Token)) { $Token = $savedToken }

if ([string]::IsNullOrWhiteSpace($Token)) {
    Write-Host ""
    Write-Host "A GitHub token with 'contents: write' on $Repo is required." -ForegroundColor Cyan
    Write-Host "Create one at: https://github.com/settings/tokens (classic: repo scope)" -ForegroundColor Gray
    $secure = Read-Host "Paste token (input is hidden)" -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try {
        $Token = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
    }
    $Token = $Token.Trim()

    if (-not [string]::IsNullOrWhiteSpace($Token)) {
        $answer = Read-Host "Save it to publish.json for next time? (y/N)"
        if ($answer -match '^(y|yes)$') {
            $payload = [ordered]@{ repo = $Repo; token = $Token }
            [System.IO.File]::WriteAllText(
                $configPath,
                ($payload | ConvertTo-Json),
                (New-Object System.Text.UTF8Encoding($false)))
            Write-Host "Saved to publish.json (already in .gitignore)." -ForegroundColor Gray
        }
    }
}

if ([string]::IsNullOrWhiteSpace($Token)) { throw "No token provided." }

$headers = @{
    Authorization          = "Bearer $Token"
    Accept                 = "application/vnd.github+json"
    "X-GitHub-Api-Version" = "2022-11-28"
    "User-Agent"           = "ArtkTools-Publisher"
}
$api = "https://api.github.com/repos/$Repo"

Write-Host ""
Write-Host "==> Publishing Artk Tools $version to GitHub" -ForegroundColor Cyan
Write-Host "    repo : $Repo" -ForegroundColor Gray
Write-Host "    tag  : $tag" -ForegroundColor Gray

# Find (or create) the release for this version
$release = $null
try {
    $release = Invoke-RestMethod -Uri "$api/releases/tags/$tag" -Headers $headers -Method Get
} catch {
    $status = 0
    try { $status = [int]$_.Exception.Response.StatusCode } catch { }
    if ($status -ne 404) {
        throw "GitHub API rejected the request ($status). The token may be expired or lack contents:write on ${Repo}. $($_.Exception.Message)"
    }
    $release = $null
}

if ($release) {
    Write-Host "    release already exists (id $($release.id)), reusing it" -ForegroundColor Yellow
} else {
    $body = @{
        tag_name         = $tag
        name             = "Artk Tools $version"
        body             = "Artk Tools $version"
        draft            = [bool]$Draft
        prerelease       = $false
        make_latest      = "true"
    } | ConvertTo-Json

    $release = Invoke-RestMethod -Uri "$api/releases" -Headers $headers -Method Post `
        -Body $body -ContentType "application/json; charset=utf-8"
    Write-Host "    created release (id $($release.id))" -ForegroundColor Gray
}

# Remove same-named assets so re-runs do not fail with 422 already_exists
$assets = Invoke-RestMethod -Uri "$api/releases/$($release.id)/assets" -Headers $headers -Method Get
foreach ($asset in @($assets)) {
    if ($asset -and ($asset.name -eq "ArtkTools-win-Setup.exe" -or $asset.name -eq "latest.json")) {
        Write-Host "    replacing asset $($asset.name)" -ForegroundColor Gray
        Invoke-RestMethod -Uri "$api/releases/assets/$($asset.id)" -Headers $headers -Method Delete | Out-Null
    }
}

function Publish-Asset([string]$path, [string]$name) {
    $uri = "https://uploads.github.com/repos/$Repo/releases/$($release.id)/assets?name=$([Uri]::EscapeDataString($name))"
    $sizeMb = "{0:N2} MB" -f ((Get-Item -LiteralPath $path).Length / 1MB)
    Write-Host "    uploading $name ($sizeMb) ..." -ForegroundColor Gray

    $result = Invoke-RestMethod -Uri $uri -Headers $headers -Method Post `
        -InFile $path -ContentType "application/octet-stream" -TimeoutSec 3600
    Write-Host "      ok: $($result.browser_download_url)" -ForegroundColor DarkGray
}

Publish-Asset $setupPath "ArtkTools-win-Setup.exe"
Publish-Asset $manifest  "latest.json"

Write-Host ""
Write-Host "==> Published v$version" -ForegroundColor Green
Write-Host "    $($release.html_url)" -ForegroundColor Gray
Write-Host "    updater: https://github.com/$Repo/releases/latest/download/latest.json" -ForegroundColor Gray
