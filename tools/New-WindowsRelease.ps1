[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$Version,
    [Parameter(Mandatory)][string]$BuildDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$Vpk,
    [ValidatePattern('^KnowledgeClipper(-[a-z][a-z0-9]+)?$')][string]$AppId = 'KnowledgeClipper'
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$source = (Resolve-Path -LiteralPath $BuildDirectory).Path
$root = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $root) { throw "发行输出已存在，请指定新目录。$root" }
if (-not (Test-Path -LiteralPath (Join-Path $source 'KnowledgeClipper.exe'))) { throw '找不到全新桌面构建。' }
foreach ($marker in @('candidate-integration.json', 'candidate-file-manifest.v1.json', 'desktop-build-receipt.v1.json', 'sq.version')) {
    if (Test-Path -LiteralPath (Join-Path $source $marker)) { throw '发行必须使用全新构建目录。' }
}

$payload = Join-Path $root 'payload'
$releases = Join-Path $root 'assets'
New-Item -ItemType Directory -Path $payload, $releases | Out-Null
$files = Get-ChildItem -LiteralPath $source -Recurse -File -Force
foreach ($file in $files) {
    $relative = [IO.Path]::GetRelativePath($source, $file.FullName)
    $parts = $relative.Split([IO.Path]::DirectorySeparatorChar)
    if ($parts -contains '__pycache__' -or $file.Extension -in '.pdb', '.pyc') { continue }
    if ($relative -eq 'appsettings.json') { continue }
    if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
        $file.Name -match '^(\.env($|\.)|credentials\.json|.*(?:cookie|token).*\.json|settings\.json|.*\.log$)' -or
        $parts[0] -in 'jobs', 'language-drafts', 'excerpt-sessions', 'excerpt-cards', 'logs') {
        throw "构建输出含有不允许发行的文件。$relative"
    }
    $destination = Join-Path $payload $relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $destination
}
Copy-Item -LiteralPath (Join-Path $project 'distribution/windows/appsettings.json') -Destination $payload
foreach ($required in @('coreclr.dll', 'Velopack.dll', 'chat-view/index.html', 'chat-view/math/mathcat_bg.wasm', 'helpers/node_modules/selection-hook/package.json')) {
    if (-not (Test-Path -LiteralPath (Join-Path $payload $required))) { throw "发行缺少文件。$required" }
}
python (Join-Path $PSScriptRoot 'write_desktop_build_receipt.py') --root $payload --build-id "windows-$Version"
if ($LASTEXITCODE -ne 0) { throw '生成发布清单失败。' }

$diagnosticArguments = @{
    FilePath = Join-Path $payload 'KnowledgeClipper.exe'
    ArgumentList = '--startup-diagnostic'
    WindowStyle = 'Hidden'
    Wait = $true
    PassThru = $true
    RedirectStandardOutput = Join-Path $root 'startup.json'
}
$diagnostic = Start-Process @diagnosticArguments
if ($diagnostic.ExitCode -ne 0) { throw "发布包启动诊断失败。$($diagnostic.ExitCode)" }

$title = if ($AppId -ceq 'KnowledgeClipper') { '零碎知识剪藏' } else { $AppId }
$packArguments = @('pack', '--packId', $AppId, '--packVersion', $Version, '--packTitle', $title,
    '--packAuthors', 'Memo Edu', '--packDir', $payload, '--outputDir', $releases, '--mainExe', 'KnowledgeClipper.exe',
    '--runtime', 'win-x64', '--channel', 'win', '--framework', 'webview2', '--delta', 'None', '--noPortable', '--noDefaultExclude')
& $Vpk @packArguments
if ($LASTEXITCODE -ne 0) { throw 'Velopack 打包失败。' }
$installer = Join-Path $releases "$AppId-win-Setup.exe"
$feed = Join-Path $releases 'releases.win.json'
if (-not (Test-Path -LiteralPath $installer) -or -not (Test-Path -LiteralPath $feed)) {
    throw '发行缺少安装程序或更新清单。'
}
$assets = (Get-Content -LiteralPath $feed -Raw | ConvertFrom-Json).Assets
if ($assets.Count -ne 1 -or $assets[0].Version -ne $Version -or $assets[0].PackageId -ne $AppId) {
    throw '更新清单与本次版本不一致。'
}
$package = Join-Path $releases $assets[0].FileName
if ((Get-FileHash -LiteralPath $package).Hash -ne $assets[0].SHA256) { throw '更新包 SHA-256 校验失败。' }
(Get-FileHash -LiteralPath $installer).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($installer) |
    Set-Content -LiteralPath (Join-Path $releases "$AppId-win-Setup.sha256") -Encoding ascii
Write-Output $releases
