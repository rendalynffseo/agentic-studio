param([string]$OutputName = 'Agentic Studio.exe')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler was not found.' }
$icon = Join-Path $PSScriptRoot 'agenticPower.ico'
$references = @(
    (Join-Path $framework 'WPF\PresentationFramework.dll'),
    (Join-Path $framework 'WPF\PresentationCore.dll'),
    (Join-Path $framework 'WPF\WindowsBase.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'System.Web.Extensions.dll'),
    (Join-Path $framework 'System.IO.Compression.dll'),
    (Join-Path $framework 'System.IO.Compression.FileSystem.dll')
)
$arguments = @('/nologo', '/target:winexe', '/optimize+', '/utf8output', ('/out:' + (Join-Path $projectRoot $OutputName)), "/win32icon:$icon")
foreach ($reference in $references) { $arguments += '/reference:' + $reference }
$arguments += @((Join-Path $PSScriptRoot 'App.cs'), (Join-Path $PSScriptRoot 'ContentEditor.cs'), (Join-Path $PSScriptRoot 'PublishingEditor.cs'), (Join-Path $PSScriptRoot 'WorkerWindow.cs'))
$arguments += (Join-Path $PSScriptRoot 'SiteEditor.cs')
$arguments += (Join-Path $PSScriptRoot 'SitePageFields.cs')
$arguments += (Join-Path $PSScriptRoot 'HomepageModelPicker.cs')
$arguments += (Join-Path $PSScriptRoot 'VercelDeployWindow.cs')
$arguments += (Join-Path $PSScriptRoot 'SearchWindow.cs')
$arguments += (Join-Path $PSScriptRoot 'Popup.cs')
$arguments += (Join-Path $PSScriptRoot 'WebsiteCopy.cs')
$arguments += (Join-Path $PSScriptRoot 'ThemeWindow.cs')
$arguments += (Join-Path $PSScriptRoot 'SchemaTools.cs')
$arguments += (Join-Path $PSScriptRoot 'WidgetGallery.cs')
$arguments += (Join-Path $PSScriptRoot 'Prerequisites.cs')
$arguments += (Join-Path $PSScriptRoot 'Office.cs')
$arguments += (Join-Path $PSScriptRoot 'OfficeLife.cs')
$arguments += (Join-Path $PSScriptRoot 'OfficeEdit.cs')
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed.' }
Write-Output ('Built: ' + (Join-Path $projectRoot $OutputName))
