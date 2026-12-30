param([string]$PlayniteDirectory = "$env:LOCALAPPDATA\Playnite")
$ErrorActionPreference = 'Stop'
[void][Reflection.Assembly]::LoadFrom((Join-Path $PlayniteDirectory 'Playnite.SDK.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PlayniteDirectory 'Newtonsoft.Json.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'dist\extension\AureliaSteam.dll'))
$type = $assembly.GetType('AureliaSteam.AureliaPlugin')
$static = [Reflection.BindingFlags]'NonPublic,Static'
function Assert([bool]$condition, [string]$message) { if (!$condition) { throw $message } }

$account = $type.GetMethod('AccountLabel',$static)
Assert ($account.Invoke($null,@('{"persona_name":"Pirula Azul","account_name":"pirula","email":"private@example.org"}')) -ceq 'Pirula Azul (pirula)') 'Public and login names'
Assert ($account.Invoke($null,@('{"persona_name":"Alias"}')) -ceq 'Alias') 'Public only'
Assert ($account.Invoke($null,@('{"account_name":"user"}')) -ceq 'user') 'Login only'
$due = $type.GetMethod('CheckDue',$static)
$last = [DateTime]::new(2026,1,31,12,0,0,[DateTimeKind]::Utc)
Assert ($due.Invoke($null,@(0,$last,$last))) 'Every launch'
Assert (!$due.Invoke($null,@(6,[DateTime]::MinValue,$last))) 'Manual only'
$dates = @($last.AddDays(1),$last.AddDays(7),$last.AddMonths(1),$last.AddMonths(3),$last.AddMonths(6))
for ($i=0; $i -lt $dates.Count; $i++) {
    Assert (!$due.Invoke($null,@(($i+1),$last,$dates[$i].AddSeconds(-1)))) "Early $i"
    Assert ($due.Invoke($null,@(($i+1),$last,$dates[$i]))) "Due $i"
}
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
$depotLanguages = $type.GetMethod('DepotLanguages', $static)
$report = '{"app_id":550,"depots":[{"config":"os: linux, lang: german"},{"config":"os: windows,linux, lang: spanish"},{"config":"lang: spanish"},{"config":"lang: french"},{"config":"lang: bad --flag"}]}'
Assert (($depotLanguages.Invoke($null,@($report,'550')) -join ',') -eq 'english,french,spanish') 'Windows depot languages'
Assert ($depotLanguages.Invoke($null,@($report,'620')).Length -eq 0) 'Wrong app ID'
$parseTransfer = $type.GetMethod('TransferAppId',$static)
foreach ($key in '550','install-550','install-550-spanish','language-550-german','verify-550') {
    Assert ($parseTransfer.Invoke($null,@($key)) -eq '550') "UDM task $key"
}
foreach ($key in 'language-550','language-550-','install-550-spanish --other','language-0-french','install-550-en-es','verify-0','verify-550-spanish','verify-550 --force') {
    Assert ($null -eq $parseTransfer.Invoke($null,@($key))) "Unsafe UDM task $key"
}
$command = $type.GetMethod('TransferCommand',$static)
Assert ($command.Invoke($null,@('install-550','C:Steam Games')) -eq 'install 550 --platform windows --library "C:Steam Games"') 'Default omits language'
Assert ($command.Invoke($null,@('install-550-spanish','C:Steam Games')) -eq 'install 550 --platform windows --library "C:Steam Games" --language spanish') 'Install language after resume'
Assert ($command.Invoke($null,@('language-550-spanish',$null)) -eq 'set-language 550 spanish') 'Change installed language'
Assert ($command.Invoke($null,@('550',$null)) -eq 'update 550') 'Normal update'
Assert ($command.Invoke($null,@('verify-550',$null)) -eq 'verify 550') 'Verify after resume'
foreach ($key in 'install-550+0','install-550+550','install-550+5,5','install-550+5 --force','install-550++5','verify-550+none','dlc-550-550','dlc-550-0','dlc-550-1+2','dlc-550-1 --force') {
    Assert ($null -eq $parseTransfer.Invoke($null,@($key))) "Invalid DLC task $key"
}
$buildKey = $type.GetMethod('InstallKey',$static)
$key = $buildKey.Invoke($null,@('550','spanish','15,16'))
Assert ($parseTransfer.Invoke($null,@($key)) -eq '550') 'Selected DLC parent on resume'
Assert ($command.Invoke($null,@($key,'C:Steam')) -eq 'install 550 --platform windows --library "C:Steam" --language spanish --dlcs 15,16') 'Resume with DLC and language'
Assert ($command.Invoke($null,@('install-550+none','C:Steam')) -eq 'install 550 --platform windows --library "C:Steam" --skip-dlcs') 'Base only'
Assert ($command.Invoke($null,@('dlc-550-17',$null)) -eq 'install 17 --platform windows') 'Add standalone DLC'
Assert ($parseTransfer.Invoke($null,@('dlc-550-17')) -eq '550') 'DLC conflict checks use parent'
$parsePreview = $type.GetMethod('ParsePreview',$static)
$fixture = '{"app_id":550,"base":{"disk_size":1000,"download_size":500},"dlcs":[{"app_id":15,"owned":true,"selected":false,"disk_size":100,"download_size":40},{"app_id":16,"owned":true,"disk_size":200,"download_size":0},{"app_id":17,"owned":false,"selected":true,"disk_size":500,"download_size":300}]}'
$preview = $parsePreview.Invoke($null,@($fixture,'550'))
$instanceFlags = [Reflection.BindingFlags]'NonPublic,Instance'
$pt = $preview.GetType()
$selection = $pt.GetMethod('Selection',$instanceFlags)
Assert ($selection.Invoke($preview,$null) -eq '15,16') 'All eligible DLC selected by default'
Assert ($pt.GetField('Size',$instanceFlags).GetValue($preview) -eq 1300) 'Disk space with selected DLC'
Assert ($pt.GetField('Download',$instanceFlags).GetValue($preview) -eq 640) 'Download with missing DLC size'
foreach ($row in $pt.GetField('Content',$instanceFlags).GetValue($preview)) {
    $row.GetType().GetField('Selected',$instanceFlags).SetValue($row,$false)
}
$pt.GetMethod('Recalculate',$instanceFlags).Invoke($preview,$null)
Assert ($selection.Invoke($preview,$null) -eq 'none') 'Empty DLC selection'
Assert ($pt.GetField('Size',$instanceFlags).GetValue($preview) -eq 1000) 'Base disk'
Assert ($pt.GetField('Download',$instanceFlags).GetValue($preview) -eq 500) 'Base download'
$unlicensed = $parsePreview.Invoke($null,@('{"app_id":550,"base":{"disk_size":100,"download_size":60},"dlcs":[{"app_id":16,"owned":false,"disk_size":300},{"app_id":17,"owned":null}]}','550'))
Assert ($pt.GetField('Content',$instanceFlags).GetValue($unlicensed).Count -eq 0) 'No unlicensed or unknown DLC visible'
Assert ($selection.Invoke($unlicensed,$null) -eq 'none') 'Skip DLC without a confirmed license'
Assert ($pt.GetField('Size',$instanceFlags).GetValue($unlicensed) -eq 100) 'Only base disk size without licenses'
Assert ($pt.GetField('Download',$instanceFlags).GetValue($unlicensed) -eq 60) 'Only base download without licenses'
$legacy = $parsePreview.Invoke($null,@('{"app_id":550,"disk_size":1234}','550'))
Assert ($null -eq $selection.Invoke($legacy,$null)) 'Legacy CLI omits DLC flags'
Assert ($pt.GetField('Download',$instanceFlags).GetValue($legacy) -eq 1234) 'Legacy approximation'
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
