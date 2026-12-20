param(
    [string]$PlayniteDirectory = "$env:LOCALAPPDATA\Playnite",
    [string]$ManagerDirectory = "$env:APPDATA\Playnite\Extensions\UnifiedDownloadManager"
)
$ErrorActionPreference = 'Stop'
foreach ($file in "$PlayniteDirectory\Playnite.SDK.dll", "$PlayniteDirectory\Newtonsoft.Json.dll", "$ManagerDirectory\UnifiedDownloadManagerApi.dll") {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Falta $file. Comprueba -PlayniteDirectory y -ManagerDirectory."
    }
}

$msbuild = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
$project = Join-Path $PSScriptRoot 'AureliaSteam.csproj'
$playnite = (Resolve-Path -LiteralPath $PlayniteDirectory).Path.TrimEnd('\')
$manager = (Resolve-Path -LiteralPath $ManagerDirectory).Path.TrimEnd('\')
& $msbuild $project /nologo /verbosity:minimal /target:Rebuild /property:Configuration=Release "/property:PlayniteDirectory=$playnite" "/property:ManagerDirectory=$manager" | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Error de compilación con MSBuild.' }

$bin = Join-Path $PSScriptRoot 'bin\Release'
$version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $bin 'AureliaSteam.dll')).Version.ToString(3)
$dist = Join-Path $PSScriptRoot 'dist'
$stage = Join-Path $dist 'extension'
New-Item (Join-Path $stage 'Localization') -ItemType Directory -Force | Out-Null
$files = @('extension.yaml', 'icon.png', 'AureliaSteam.dll', 'AureliaPlay.exe', 'UnifiedDownloadManagerApi.dll',
    'UnifiedDownloadManager-LICENSE.txt', 'LICENSE', 'NOTICE.txt')
foreach ($locale in Get-ChildItem (Join-Path $PSScriptRoot 'Localization') -Filter '*.xaml' -File) {
    $files += "Localization/$($locale.Name)"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$package = Join-Path $dist "AureliaSteam-$version.pext"
$archive = [IO.Compression.ZipFile]::Open("$package.tmp", 'Create')
try {
    foreach ($name in $files) {
        $dest = Join-Path $stage $name
        Copy-Item -LiteralPath (Join-Path $bin $name) -Destination $dest -Force
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $dest, $name) | Out-Null
    }
} finally { $archive.Dispose() }
Move-Item -LiteralPath "$package.tmp" -Destination $package -Force
Write-Output $package
