# Prepares the built-in runtime that the installer carries, so a new PC needs no downloads:
#   .runtime-cache/node   official Node.js LTS for Windows x64 (SHA-256 checked against nodejs.org)
#   .runtime-cache/codex  the Codex AI engine for Windows x64 (from the @openai/codex npm package)
#   .runtime-cache/versions.json
# The cache is reused until -Refresh is passed or the versions file is missing.
param([switch]$Refresh)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$cache = if ($env:AGENTIC_RUNTIME_CACHE) { $env:AGENTIC_RUNTIME_CACHE } else { Join-Path $env:LOCALAPPDATA 'agenticPower-build\runtime-cache' }  # outside OneDrive/synced folders
$versionsFile = Join-Path $cache 'versions.json'
if (-not $Refresh -and (Test-Path $versionsFile) -and (Test-Path (Join-Path $cache 'node\node.exe')) -and
    (Get-ChildItem (Join-Path $cache 'codex') -Recurse -Filter codex.exe -ErrorAction SilentlyContinue)) {
    Write-Host ('Built-in runtime ready: ' + (Get-Content $versionsFile -Raw))
    return
}
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (Test-Path $cache) { Remove-Item $cache -Recurse -Force }
New-Item -ItemType Directory $cache | Out-Null
$headers = @{ 'User-Agent' = 'agenticPower-build' }

# Node.js LTS (portable zip)
$release = (Invoke-RestMethod 'https://nodejs.org/dist/index.json' -Headers $headers) |
    Where-Object { $_.lts -and ($_.files -contains 'win-x64-zip') } | Select-Object -First 1
$version = $release.version
$name = "node-$version-win-x64"
$sums = (Invoke-WebRequest "https://nodejs.org/dist/$version/SHASUMS256.txt" -Headers $headers -UseBasicParsing).Content
$expected = (($sums -split "`n") | Where-Object { $_ -match "  $name\.zip$" } | Select-Object -First 1).Split(' ')[0]
$zip = Join-Path $cache "$name.zip"
Write-Host "Downloading Node.js $version"
Invoke-WebRequest "https://nodejs.org/dist/$version/$name.zip" -OutFile $zip -Headers $headers -UseBasicParsing
$actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actual -ne $expected.ToLowerInvariant()) { throw "Node.js download failed its SHA-256 check ($actual)" }
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $cache)
Rename-Item (Join-Path $cache $name) 'node'
Remove-Item $zip

# Codex AI engine (the Windows binary package; the JavaScript wrapper is not needed)
$npmDir = Join-Path $cache 'npm-temp'
New-Item -ItemType Directory $npmDir | Out-Null
$node = Join-Path $cache 'node\node.exe'
$npm = Join-Path $cache 'node\node_modules\npm\bin\npm-cli.js'
Write-Host 'Installing the Codex AI engine'
& $node $npm install '@openai/codex@latest' --prefix $npmDir --no-audit --no-fund --loglevel=error
if ($LASTEXITCODE -ne 0) { throw 'Could not download the Codex AI engine.' }
$codexExe = Get-ChildItem (Join-Path $npmDir 'node_modules') -Recurse -Filter codex.exe | Select-Object -First 1
if (-not $codexExe) { throw 'codex.exe was not found in the Codex package.' }
$vendor = $codexExe.Directory.Parent.FullName
Copy-Item $vendor (Join-Path $cache 'codex') -Recurse
$codexVersion = (& (Get-ChildItem (Join-Path $cache 'codex') -Recurse -Filter codex.exe | Select-Object -First 1).FullName --version) -join ' '
Remove-Item $npmDir -Recurse -Force

@{ node = $version; codex = $codexVersion.Trim(); prepared_at = (Get-Date).ToUniversalTime().ToString('o') } |
    ConvertTo-Json | Set-Content $versionsFile -Encoding ascii
Write-Host ('Built-in runtime ready: ' + (Get-Content $versionsFile -Raw))
