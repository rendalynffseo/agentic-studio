param([ValidateRange(0, [long]::MaxValue)][long]$ReleaseNumber = 0)
$ErrorActionPreference = 'Stop'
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

    [void][IO.Directory]::CreateDirectory($outputDirectory)
    $arguments = @('/nologo', '/target:winexe', '/optimize+', "/out:$outputPath",
        "/resource:$payloadPath,payload.zip", "/win32icon:$PSScriptRoot\agenticPower.ico",
        '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll',
        '/reference:System.Windows.Forms.dll', '/reference:Microsoft.CSharp.dll',
        '/reference:System.Web.Extensions.dll', (Join-Path $PSScriptRoot 'Installer.cs'),
        (Join-Path $PSScriptRoot 'DesktopUpdate.cs'))
    & (Join-Path $framework 'csc.exe') $arguments
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    Copy-Item -LiteralPath $payloadPath -Destination (Join-Path $outputDirectory 'agenticPower-update.zip')
    Get-Item -LiteralPath $outputPath
} finally {
    if (Test-Path -LiteralPath $payloadPath) { Remove-Item -LiteralPath $payloadPath }
}
