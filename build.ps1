param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version = '1.0.0',
    [string] $AudioPath = (Join-Path $PSScriptRoot 'assets\completion.mp3')
)

$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'slashkai-pideo-hownloader.exe'
$source = Join-Path $PSScriptRoot 'VideoDownloader.cs'
$installer = Join-Path $PSScriptRoot 'ToolInstaller.cs'
$soundPlayer = Join-Path $PSScriptRoot 'CompletionSound.cs'
$icon = Join-Path $PSScriptRoot 'app.ico'
$audio = (Resolve-Path -LiteralPath $AudioPath).Path
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$presentation = Join-Path $framework 'WPF\PresentationCore.dll'
$windowsBase = Join-Path $framework 'WPF\WindowsBase.dll'
$metadata = Join-Path ([IO.Path]::GetTempPath()) ('slashkai-build-' + [Guid]::NewGuid().ToString('N') + '.cs')
$timestamp = [DateTimeOffset]::UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'", [Globalization.CultureInfo]::InvariantCulture)

try {
    $buildSource = @"
using System.Reflection;
[assembly: AssemblyTitle("slashkai-pideo-hownloader")]
[assembly: AssemblyProduct("slashkai-pideo-hownloader")]
[assembly: AssemblyVersion("$Version.0")]
[assembly: AssemblyFileVersion("$Version.0")]
[assembly: AssemblyInformationalVersion("$Version")]

internal static class BuildInfo
{
    internal const string Version = "$Version";
    internal const string Timestamp = "$timestamp";
}
"@
    [IO.File]::WriteAllText($metadata, $buildSource)
    & $compiler /nologo /target:winexe /codepage:65001 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/r:$presentation" "/r:$windowsBase" "/win32icon:$icon" "/resource:$icon,app.ico" "/resource:$audio,completion.mp3" "/out:$output" $source $installer $soundPlayer $metadata
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    Get-Item -LiteralPath $output
} finally {
    if (Test-Path -LiteralPath $metadata) { Remove-Item -LiteralPath $metadata }
}
