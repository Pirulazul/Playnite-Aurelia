param([string]$PlayniteDirectory = "$env:LOCALAPPDATA\Playnite")
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Join-Path $PlayniteDirectory 'Playnite.SDK.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PlayniteDirectory 'Newtonsoft.Json.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'dist\extension\AureliaSteam.dll'))
$type = $assembly.GetType('AureliaSteam.AureliaPlugin')
$static = [Reflection.BindingFlags]'NonPublic,Static'
function Assert([bool]$condition, [string]$message) { if (!$condition) { throw $message } }

$policy = $type.GetMethod('ConfigureDaemon', $static)
foreach ($transfer in $false, $true) {
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.UseShellExecute = $false
    $info.EnvironmentVariables['AURELIA_NO_DAEMON'] = '0'
    $info.EnvironmentVariables['LANG'] = 'C.UTF-8'
    $policy.Invoke($null, @($info.PSObject.BaseObject, $transfer))
    Assert ($info.EnvironmentVariables['LANG'] -ne 'C.UTF-8') 'Missing locale fallback'
    $info.EnvironmentVariables['LANG'] = 'fr_FR.UTF-8'
    $policy.Invoke($null, @($info.PSObject.BaseObject, $transfer))
    Assert ($info.EnvironmentVariables['LANG'] -eq 'fr_FR.UTF-8') 'Explicit locale overwritten'
    if ($transfer) {
        Assert (!$info.EnvironmentVariables.ContainsKey('AURELIA_NO_DAEMON')) 'Transfer cannot reach daemon'
        Assert ($info.EnvironmentVariables['AURELIA_DAEMON_IDLE_TIMEOUT'] -eq '1') 'Idle timeout'
    } else {
        Assert ($info.EnvironmentVariables['AURELIA_NO_DAEMON'] -eq '1') 'Query can spawn daemon'
    }
}
$merge = $type.GetMethod('MergeCatalog', $static)
$choose = $type.GetMethod('PreferredLanguage', $static)
foreach ($case in @(
    'es-ES|english,spanish|english|spanish',
    'es-MX|english,spanish,latam|english|latam',
    'es-AR|english,spanish|english|spanish',
    'es-ES|english,french|french|french',
    'pt-BR|portuguese,brazilian|portuguese|brazilian',
    'zh-Hant-TW|schinese,tchinese|schinese|tchinese',
    'de-DE|english,german|english|german',
    'fr-FR|english|english|english'
)) {
    $locale,$available,$fallback,$expected = $case.Split('|')
    $actual = $choose.Invoke($null,@($locale,$available.Split(','),$fallback))
    Assert ($actual -eq $expected) "Language choice $case"
}
$parseTransfer = $type.GetMethod('TransferAppId',$static)
foreach ($key in '550','install-550','install-550-spanish','language-550-german','verify-550') {
    Assert ($parseTransfer.Invoke($null,@($key)) -eq '550') "UDM task $key"
}
foreach ($key in 'language-550','language-550-','install-550-spanish --other','language-0-french','install-550-en-es','verify-0','verify-550-spanish','verify-550 --force') {
    Assert ($null -eq $parseTransfer.Invoke($null,@($key))) "Unsafe UDM task $key"
}
$command = $type.GetMethod('TransferCommand',$static)
Assert ($command.Invoke($null,@('install-550-spanish','C:Steam Games')) -eq 'install 550 --platform windows --library "C:Steam Games" --language spanish') 'Install language after resume'
Assert ($command.Invoke($null,@('language-550-spanish',$null)) -eq 'set-language 550 spanish') 'Change installed language'
Assert ($command.Invoke($null,@('550',$null)) -eq 'update 550') 'Normal update'
Assert ($command.Invoke($null,@('verify-550',$null)) -eq 'verify 550') 'Verify after resume'
$confirm = $type.GetMethod('ConfirmVerification',$static)
$confirm.Invoke($null,@('{"app_id":550,"status":"verified"}','550'))
$pending = $type.GetMethod('PendingVerification',$static)
$job = [Activator]::CreateInstance($pending.GetParameters()[0].ParameterType)
$job.gameID = 'verify-550'
foreach ($status in 'Running','Queued','Paused','Completed','Canceled','Error') {
    $job.status = $status
    Assert ($pending.Invoke($null,@($job)) -eq ($status -in 'Running','Queued','Paused')) "Verification conflict $status"
}
$parameters = $merge.GetParameters()
$games = [Activator]::CreateInstance($parameters[0].ParameterType)
$steam = [Activator]::CreateInstance($parameters[2].ParameterType)
$activity = [Activator]::CreateInstance($parameters[3].ParameterType)
[void]$steam.Add('9')
$recent = [DateTimeOffset]::FromUnixTimeSeconds(1700000100).LocalDateTime
$activity.Add('1', $recent)
$normal = [Newtonsoft.Json.Linq.JArray]::Parse('[{"app_id":1,"name":"Normal","last_played":1700000000},{"app_id":2,"name":"Shared","last_played":1700000000},{"app_id":9,"name":"Official"},{"app_id":4,"name":"Never played"}]')
[void]$merge.Invoke($null, @($games, $normal, $steam, $activity, $false))
Assert ($games.Count -eq 3) 'Normal catalog or Steam duplicate filtering'
Assert ($games['1'].LastActivity -eq $recent) 'Newer Playnite activity was overwritten'
Assert ($games['2'].LastActivity -eq [DateTimeOffset]::FromUnixTimeSeconds(1700000000).LocalDateTime) 'Unix timestamp conversion'
Assert ($null -eq $games['4'].LastActivity) 'Missing last_played should be null'
$licenses = [Newtonsoft.Json.Linq.JArray]::Parse('[{"app_id":1,"name":"Duplicate","pics_type":"Game","last_played":1700000200},{"app_id":3,"name":"Claimed","pics_type":"game","last_played":null},{"app_id":5,"name":"DLC","pics_type":"DLC"},{"app_id":6,"name":"Demo","pics_type":"Demo"},{"app_id":7,"name":"Tool","pics_type":"Tool"},{"app_id":8,"name":"Unknown"},{"app_id":9,"name":"Official","pics_type":"Game"}]')
[void]$merge.Invoke($null, @($games, $licenses, $steam, $activity, $true))
Assert ($games.Count -eq 4 -and $games.ContainsKey('2') -and $games.ContainsKey('3')) 'Licence union, family sharing or type filtering'
Assert ($games['1'].Name -eq 'Normal' -and $games['1'].LastActivity -eq [DateTimeOffset]::FromUnixTimeSeconds(1700000200).LocalDateTime) 'Duplicate merge or newer Steam activity'
$read = $type.GetMethod('ReadLastPlayed', $static)
foreach ($json in '0','-1','null','"invalid"','4294967296') {
    Assert ($null -eq $read.Invoke($null, (, [Newtonsoft.Json.Linq.JToken]::Parse($json)))) "Invalid timestamp $json"
}
$errorMethod = $type.GetMethod('CommandError', $static)
Assert ($errorMethod.Invoke($null,@(91,'steam_downloading')).GetType().Name -eq 'SteamDownloadingException') 'Steam download takeover classification'
Assert ($errorMethod.Invoke($null,@(1,'other error')).GetType().Name -eq 'IOException') 'Unrelated errors should remain errors'
$option = [Activator]::CreateInstance($assembly.GetType('AureliaSteam.Options'))
Assert (!$option.ImportLicensedGames) 'Licence import should be opt-in'
$folders = $assembly.GetType('AureliaSteam.SteamFolders')
$installed = $folders.GetMethod('InstalledDirectory', $static)
$root = Join-Path ([IO.Path]::GetTempPath()) ('AureliaCompatibility-' + [Guid]::NewGuid().ToString('N'))
$apps = Join-Path $root 'steamapps'
$common = Join-Path $apps 'common'
$gameDir = Join-Path $common 'Example'
$manifest = Join-Path $apps 'appmanifest_3.acf'
try {
    [void][IO.Directory]::CreateDirectory($gameDir)
    foreach ($flag in 4, 6, 1028) {
        [IO.File]::WriteAllLines($manifest, @('"appid" "3"', ('"StateFlags" "' + $flag + '"'), '"installdir" "Example"'))
        $result = $installed.Invoke($null, @($root.PSObject.BaseObject,'3',$true))
        Assert (($null -ne $result) -eq ($flag -eq 4)) "Takeover manifest flags $flag"
    }
} finally {
    if ([IO.File]::Exists($manifest)) { [IO.File]::Delete($manifest) }
    foreach ($dir in $gameDir,$common,$apps,$root) {
        if ([IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir) }
    }
}
Write-Output 'Compatibility tests passed.'
