param([string]$PlayniteDirectory = "$env:LOCALAPPDATA\Playnite", [string]$ManagerDirectory = "$env:APPDATA\Playnite\Extensions\UnifiedDownloadManager")
$ErrorActionPreference = 'Stop'
$sdk = Join-Path $PlayniteDirectory 'Playnite.SDK.dll'
if (!(Test-Path -LiteralPath $sdk)) { throw "Indica la carpeta de Playnite con -PlayniteDirectory." }
$framework = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
$dist = Join-Path $PSScriptRoot 'dist'
$stage = Join-Path $dist 'extension'
New-Item $stage -ItemType Directory -Force | Out-Null
$dll = Join-Path $stage 'AureliaSteam.dll'
& "$framework\csc.exe" /nologo /target:library /optimize+ /codepage:65001 "/out:$dll" "/reference:$sdk" "/reference:$ManagerDirectory\UnifiedDownloadManagerApi.dll" "/reference:$PlayniteDirectory\Newtonsoft.Json.dll" "/reference:$framework\System.Xaml.dll" "/reference:$framework\WPF\PresentationFramework.dll" "/reference:$framework\WPF\PresentationCore.dll" "/reference:$framework\WPF\WindowsBase.dll" (Join-Path $PSScriptRoot 'AureliaPlugin.cs') (Join-Path $PSScriptRoot 'SteamFolders.cs') (Join-Path $PSScriptRoot 'Updates.cs') (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'Library.cs') (Join-Path $PSScriptRoot 'VersionCheck.cs')
if ($LASTEXITCODE -ne 0) { throw 'Error de compilación.' }
$manifest = Join-Path $PSScriptRoot 'extension.yaml'
Copy-Item -LiteralPath $manifest -Destination $stage -Force
Copy-Item "$ManagerDirectory\UnifiedDownloadManagerApi.dll" $stage -Force
foreach ($file in 'LICENSE', 'NOTICE.txt', 'UnifiedDownloadManager-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $stage -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$version = (Select-String '^Version: (.+)$' $manifest).Matches.Groups[1].Value
$package = Join-Path $dist "AureliaSteam-$version.pext"
$archive = [IO.Compression.ZipFile]::Open("$package.tmp", 'Create')
try {
    foreach ($name in 'extension.yaml', 'AureliaSteam.dll', 'UnifiedDownloadManagerApi.dll', 'UnifiedDownloadManager-LICENSE.txt', 'LICENSE', 'NOTICE.txt') {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $stage $name), $name) | Out-Null
    }
} finally { $archive.Dispose() }
Move-Item -LiteralPath "$package.tmp" -Destination $package -Force
Write-Output $package
