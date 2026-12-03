param([ValidateRange(0, [long]::MaxValue)][long]$ReleaseNumber = 0, [switch]$NoRuntime)
$ErrorActionPreference = 'Stop'
# A local build takes the newest published release number, so the app's GitHub auto-update does not
# replace it with an older release on first launch. The next CI release has a higher number and still updates it.
if ($ReleaseNumber -eq 0) {
    try {
        $latest = Invoke-RestMethod -Uri 'https://api.github.com/repos/rendalynffseo/agentic-studio/releases/latest' -Headers @{ 'User-Agent' = 'agenticPower-build' } -TimeoutSec 15
        if ($latest.tag_name -match '^desktop-(\d+)$') { $ReleaseNumber = [long]$Matches[1]; Write-Host "Local build stamped as release $ReleaseNumber" }
    } catch { Write-Warning 'Could not read the latest release number; this local build may be replaced by the GitHub release on launch.' }
}
$projectRoot = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$outputDirectory = Join-Path $projectRoot 'dist'
$outputPath = Join-Path $outputDirectory 'agenticPower-Setup.exe'
$payloadPath = Join-Path ([IO.Path]::GetTempPath()) ("agenticPower-" + [guid]::NewGuid() + ".zip")

Add-Type -AssemblyName System.IO.Compression.FileSystem
$tracked = git -C $projectRoot ls-files
if ($LASTEXITCODE -ne 0) { throw 'Could not list the release files.' }
$payloadFiles = @($tracked | Where-Object {
    $_ -match '^(agents|config|dashboard|lib|templates|vendor/templates)/' -or
    $_ -match '^scripts/(content-agent|desktop-worker|template-agent)\.mjs$' -or
    $_ -in @('AGENTS.md', 'ORCHESTRATOR.md', 'README.md', 'START-HERE.md',
        'dashboard-server.mjs', 'package.json', 'workflow.mjs', 'desktop/Theme.xaml',
        'desktop/README.md', 'desktop/WORKER.md')
})
$payloadFiles += @('Agentic Studio.exe', 'desktop/agenticPower.ico')
# Publisher's Google sign-in client: kept out of git (public repo), added from a local file or a CI secret.
if ((Test-Path (Join-Path $projectRoot 'config/google-oauth.json')) -and -not ($payloadFiles -contains 'config/google-oauth.json')) { $payloadFiles += 'config/google-oauth.json' }

try {
    $archive = [IO.Compression.ZipFile]::Open($payloadPath, 'Create')
    try {
        foreach ($file in $payloadFiles) {
            $source = Join-Path $projectRoot $file
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $source, $file, 'Optimal')
        }
        $versionEntry = $archive.CreateEntry('desktop/release-version.txt')
        $versionWriter = [IO.StreamWriter]::new($versionEntry.Open())
        try { $versionWriter.Write($ReleaseNumber) } finally { $versionWriter.Dispose() }
    } finally {
        $archive.Dispose()
    }

    # Built-in runtime (Node.js + Codex AI engine) so a new PC needs no downloads. Kept as its own
    # resource: app updates stay small, the runtime changes only when the installer is run.
    $runtimeResource = @()
    if (-not $NoRuntime) {
        & (Join-Path $PSScriptRoot 'fetch-runtime.ps1')
        $cache = if ($env:AGENTIC_RUNTIME_CACHE) { $env:AGENTIC_RUNTIME_CACHE } else { Join-Path $env:LOCALAPPDATA 'agenticPower-build\runtime-cache' }  # outside OneDrive/synced folders
        $runtimeZip = Join-Path $cache 'runtime.zip'
        $runtimeXz = Join-Path $cache 'runtime.tar.xz'
        $versions = Join-Path $cache 'versions.json'
        # Preferred: xz (maximum level) with Windows' built-in tar, about 40% smaller than zip.
        $tar = Join-Path $env:WINDIR 'System32\tar.exe'
        if ((Test-Path $tar) -and (-not (Test-Path $runtimeXz) -or (Get-Item $runtimeXz).LastWriteTimeUtc -lt (Get-Item $versions).LastWriteTimeUtc)) {
            Write-Host 'Compressing the built-in runtime with xz (a few minutes, done once per runtime version)'
            if (Test-Path $runtimeXz) { Remove-Item $runtimeXz }
            $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            & $tar -cf $runtimeXz --xz --options 'xz:compression-level=9,xz:threads=0' -C $cache node codex versions.json 2>&1 | Out-Null
            $ok = $LASTEXITCODE -eq 0
            $ErrorActionPreference = $previous
            if (-not $ok) { Write-Warning 'This PC cannot make xz archives; using zip instead.'; if (Test-Path $runtimeXz) { Remove-Item $runtimeXz } }
            else { (Get-Item $runtimeXz).LastWriteTimeUtc = [DateTime]::UtcNow }
        }
        if (Test-Path $runtimeXz) {
            $runtimeResource = @("/resource:$runtimeXz,runtime.tar.xz", "/resource:$versions,runtime-versions.json")
        }
        elseif (-not (Test-Path $runtimeZip) -or (Get-Item $runtimeZip).LastWriteTimeUtc -lt (Get-Item $versions).LastWriteTimeUtc) {
            Write-Host 'Packing the built-in runtime (about a minute)'
            if (Test-Path $runtimeZip) { Remove-Item $runtimeZip }
            $runtime = [IO.Compression.ZipFile]::Open($runtimeZip, 'Create')
            try {
                foreach ($folder in 'node', 'codex') {
                    $base = Join-Path $cache $folder
                    foreach ($file in Get-ChildItem $base -Recurse -File) {
                        $entry = $folder + '/' + $file.FullName.Substring($base.Length + 1).Replace([string][char]92, '/')
                        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($runtime, $file.FullName, $entry, 'Optimal')
                    }
                }
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($runtime, $versions, 'versions.json', 'Optimal')
            } finally { $runtime.Dispose() }
        }
        if ($runtimeResource.Count -eq 0) { $runtimeResource = @("/resource:$runtimeZip,runtime.zip") }
    }

    [void][IO.Directory]::CreateDirectory($outputDirectory)
    $arguments = @('/nologo', '/target:winexe', '/optimize+', "/out:$outputPath",
        "/resource:$payloadPath,payload.zip", "/win32icon:$PSScriptRoot\agenticPower.ico",
        '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll',
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Core.dll', '/reference:Microsoft.CSharp.dll',
        '/reference:System.Web.Extensions.dll', (Join-Path $PSScriptRoot 'Installer.cs'),
        (Join-Path $PSScriptRoot 'DesktopUpdate.cs'))
    foreach ($resource in $runtimeResource) { $arguments += $resource }  # one argument per resource
    & (Join-Path $framework 'csc.exe') $arguments
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    Copy-Item -LiteralPath $payloadPath -Destination (Join-Path $outputDirectory 'agenticPower-update.zip')
    Get-Item -LiteralPath $outputPath
} finally {
    if (Test-Path -LiteralPath $payloadPath) { Remove-Item -LiteralPath $payloadPath }
}
