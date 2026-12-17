param([string]$PlayniteDirectory = "$env:LOCALAPPDATA\Playnite", [string]$ManagerDirectory = "$env:APPDATA\Playnite\Extensions\UnifiedDownloadManager")
$ErrorActionPreference = 'Stop'
$sdk = Join-Path $PlayniteDirectory 'Playnite.SDK.dll'
if (!(Test-Path -LiteralPath $sdk)) { throw "Indica la carpeta de Playnite con -PlayniteDirectory." }
$framework = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319"
$dist = Join-Path $PSScriptRoot 'dist'
$stage = Join-Path $dist 'extension'
New-Item $stage -ItemType Directory -Force | Out-Null
$dll = Join-Path $stage 'AureliaSteam.dll'
$manifest = Join-Path $PSScriptRoot 'extension.yaml'
$version = (Select-String '^Version: (\d+\.\d+\.\d+)$' $manifest).Matches.Groups[1].Value
$versionSource = Join-Path $dist 'AssemblyVersion.cs'
Set-Content -LiteralPath $versionSource -Value ('[assembly: System.Reflection.AssemblyVersion("' + $version + '")]') -Encoding ASCII
& "$framework\csc.exe" /nologo /target:library /optimize+ /codepage:65001 "/out:$dll" "/reference:$sdk" "/reference:$ManagerDirectory\UnifiedDownloadManagerApi.dll" "/reference:$PlayniteDirectory\Newtonsoft.Json.dll" "/reference:$framework\System.Xaml.dll" "/reference:$framework\WPF\PresentationFramework.dll" "/reference:$framework\WPF\PresentationCore.dll" "/reference:$framework\WPF\WindowsBase.dll" (Join-Path $PSScriptRoot 'AureliaPlugin.cs') (Join-Path $PSScriptRoot 'SteamFolders.cs') (Join-Path $PSScriptRoot 'InstallSelector.cs') (Join-Path $PSScriptRoot 'Loc.cs') (Join-Path $PSScriptRoot 'Updates.cs') (Join-Path $PSScriptRoot 'Settings.cs') (Join-Path $PSScriptRoot 'Library.cs') /reference:System.IO.Compression.dll (Join-Path $PSScriptRoot 'PluginUpdate.cs') (Join-Path $PSScriptRoot 'VersionCheck.cs') (Join-Path $PSScriptRoot 'Diagnostics.cs') (Join-Path $PSScriptRoot 'GameLanguages.cs') (Join-Path $PSScriptRoot 'ClientLocale.cs') $versionSource
if ($LASTEXITCODE -ne 0) { throw 'Error de compilación.' }
& "$framework\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 "/out:$stage\AureliaPlay.exe" (Join-Path $PSScriptRoot 'AureliaPlay.cs') (Join-Path $PSScriptRoot 'ClientLocale.cs') $versionSource
if ($LASTEXITCODE -ne 0) { throw 'Error al compilar AureliaPlay.' }
Copy-Item -LiteralPath $manifest -Destination $stage -Force
Copy-Item "$ManagerDirectory\UnifiedDownloadManagerApi.dll" $stage -Force
foreach ($file in 'icon.png', 'LICENSE', 'NOTICE.txt', 'UnifiedDownloadManager-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $stage -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$locales = 'en_US', 'es_ES', 'fr_FR', 'de_DE', 'it_IT', 'pt_BR'
$localization = Join-Path $stage 'Localization'
New-Item $localization -ItemType Directory -Force | Out-Null
foreach ($locale in $locales) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "Localization\$locale.xaml") -Destination $localization -Force
}
$package = Join-Path $dist "AureliaSteam-$version.pext"
$archive = [IO.Compression.ZipFile]::Open("$package.tmp", 'Create')
try {
    foreach ($name in 'extension.yaml', 'icon.png', 'AureliaSteam.dll', 'AureliaPlay.exe', 'UnifiedDownloadManagerApi.dll', 'UnifiedDownloadManager-LICENSE.txt', 'LICENSE', 'NOTICE.txt') {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $stage $name), $name) | Out-Null
    }
    foreach ($locale in $locales) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $localization "$locale.xaml"), "Localization/$locale.xaml") | Out-Null
    }
} finally { $archive.Dispose() }
Move-Item -LiteralPath "$package.tmp" -Destination $package -Force
Write-Output $package
