param([string]$PlayniteDirectory = "$env:LOCALAPPDATA\Playnite")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, System.IO.Compression.FileSystem
[void][Reflection.Assembly]::LoadFrom((Join-Path $PlayniteDirectory 'Playnite.SDK.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $PlayniteDirectory 'Newtonsoft.Json.dll'))
$version = (Select-String '^Version: (.+)$' (Join-Path $PSScriptRoot 'extension.yaml')).Matches.Groups[1].Value
$package = [IO.Compression.ZipFile]::OpenRead((Join-Path $PSScriptRoot "dist\AureliaSteam-$version.pext"))
$app = New-Object Windows.Application
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'dist\extension\AureliaSteam.dll'))
$type = $assembly.GetType('AureliaSteam.AureliaPlugin')
$instance = [Reflection.BindingFlags]'NonPublic,Instance'
$static = [Reflection.BindingFlags]'NonPublic,Static'
$plugin = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($type)
$options = [Activator]::CreateInstance($assembly.GetType('AureliaSteam.Options'))
$type.GetField('options',$instance).SetValue($plugin,$options)
$editor = [Activator]::CreateInstance($type.GetNestedType('SettingsEditor'),$instance,$null,@($plugin),$null)
$type.GetField('settings',$instance).SetValue($plugin,$editor)
function Get-Placeholders([string]$text) {
    return ([regex]::Matches($text,'\{\d+[^}]*\}').Value | Sort-Object) -join ','
}
try {
    foreach ($locale in 'en_US','es_ES','fr_FR','de_DE','it_IT','pt_BR') {
        $entry = $package.GetEntry("Localization/$locale.xaml")
        $stream = $entry.Open()
        try { $dict = [Windows.Markup.XamlReader]::Load($stream) } finally { $stream.Dispose() }
        if ($locale -eq 'en_US') { $base = $dict }
        if ($base.Count -ne $dict.Count) { throw "$locale resource count" }
        $app.Resources.MergedDictionaries.Clear()
        $app.Resources.MergedDictionaries.Add($base)
        if ($dict -ne $base) { $app.Resources.MergedDictionaries.Add($dict) }
        foreach ($key in $base.Keys) {
            $value = $dict[$key]
            if ([string]::IsNullOrWhiteSpace($value) -or [Playnite.SDK.ResourceProvider]::GetString($key) -cne $value) { throw "$locale missing $key" }
            if ((Get-Placeholders $base[$key]) -ne (Get-Placeholders $value)) { throw "$locale placeholders $key" }
            [void][string]::Format($value,1,2,3)
        }
        if ($dict['LOCAureliaSteamConfirmRemoval'].Split([char]10).Count -lt 5) { throw "$locale newlines" }
        $editor.BeginEdit()
        if ($editor.ImportLicensedGames) { throw 'licence import default' }
        $view = $plugin.GetSettingsView($false)
        $controls = $view.Content.Content.Children
        $folders = @($controls | Where-Object { $_ -is [Windows.Controls.ComboBox] })[1]
        if ($folders.SelectedIndex -ne 0 -or $folders.SelectedItem.Label -cne $dict['LOCAureliaSteamAsk']) { throw "$locale library" }
        $license = @($controls | Where-Object { $_ -is [Windows.Controls.CheckBox] -and $_.Content -ceq $dict['LOCAureliaSteamImportLicensed'] })
        if ($license.Count -ne 1 -or $license[0].IsChecked) { throw "$locale licence checkbox" }
        $license[0].IsChecked = $true
        if (!$editor.ImportLicensedGames) { throw "$locale licence binding" }
        $editor.CancelEdit()
        $menu = @($plugin.GetMainMenuItems($null))
        if ($menu[0].Description -cne $dict['LOCAureliaSteamCheckUpdates']) { throw "$locale menu" }
        if ($menu.Description -notcontains $dict['LOCAureliaSteamDoctor']) { throw "$locale doctor menu" }
        $game = [Playnite.SDK.Models.Game]::new()
        $game.GameId = '550'
        $game.PluginId = $plugin.Id
        $game.IsInstalled = $true
        $context = [Activator]::CreateInstance($type.GetMethod('GetGameMenuItems').GetParameters()[0].ParameterType)
        $context.Games = [Collections.Generic.List[Playnite.SDK.Models.Game]]::new()
        $context.Games.Add($game)
        $items = @($plugin.GetGameMenuItems($context))
        if ($items.Description -notcontains ($dict['LOCAureliaSteamVerifyWith'] -f $plugin.Name) -or
            $items.Description -notcontains ($plugin.Name + ' · ' + $dict['LOCAureliaSteamChangeLanguage'])) { throw "$locale game menu" }
        if ($items.Description -notcontains ($plugin.Name + ' · ' + $dict['LOCAureliaSteamManageDlc'])) { throw "$locale DLC menu" }
        $preview = $type.GetMethod('ParsePreview',$static).Invoke($null,@('{"app_id":550,"base":{"disk_size":100,"download_size":50},"dlcs":[{"app_id":15,"owned":true},{"app_id":16,"owned":false},{"app_id":17,"owned":null},{"app_id":18}]}','550'))
        $panel = [Windows.Controls.StackPanel]::new()
        $type.GetMethod('PopulateContent',$static).Invoke($null,@($panel,$preview,[Action]{}))
        $boxes = $panel.Children[1].Content.Children
        if ($boxes.Count -ne 1 -or !$boxes[0].IsChecked) { throw "$locale default DLC" }
        foreach ($index in 1,0) {
            $panel.Children[0].Children[$index].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
            if ($boxes[0].IsChecked -ne ($index -eq 0) -or $boxes.Count -ne 1) { throw "$locale bulk selection" }
        }
        $canVerify = $type.GetMethod('CanVerify',$static)
        if (!$canVerify.Invoke($null,@($game))) { throw "$locale installed game" }
        foreach ($flag in 'IsRunning','IsInstalling','IsLaunching','IsUninstalling') {
            $game.$flag = $true
            if ($canVerify.Invoke($null,@($game))) { throw "$locale $flag" }
            $game.$flag = $false
        }
        $game.IsInstalled = $false
        if (@($plugin.GetGameMenuItems($context)).Count) { throw "$locale uninstalled game" }
        $confirm = $type.GetMethod('ConfirmVerification',$static)
        foreach ($invalid in '{"app_id":551,"status":"verified"}','{"app_id":550,"status":"updated"}','{}','') {
            try { $confirm.Invoke($null,@($invalid,'550')); throw 'Unexpected success' }
            catch { if ($_.Exception.GetBaseException().Message -cne $dict['LOCAureliaSteamVerifyFailed']) { throw } }
        }
        $selector = [Windows.Controls.ComboBox]::new()
        $populate = $type.GetMethod('PopulateLanguages',$static)
        $codes = [string[]]@('english','spanish','french')
        $populate.Invoke($null,@($selector,$codes,$false,$null))
        if (!$selector.IsEnabled -or $selector.SelectedIndex -ne 0 -or $selector.SelectedValue -cne '' -or
            $selector.Items[0].Value -cne $dict['LOCAureliaSteamDefaultLanguage']) { throw "$locale default language" }
        $selector.SelectedIndex = 3
        $populate.Invoke($null,@($selector,[string[]]@('english','french'),$false,$selector.SelectedValue))
        if ($selector.SelectedValue -ne 'french') { throw "$locale language override" }
        $populate.Invoke($null,@($selector,[string[]]@('english'),$false,'french'))
        if ($selector.SelectedIndex -ne -1) { throw "$locale unavailable language" }
        $populate.Invoke($null,@($selector,[string[]]@('english'),$false,$null))
        if (!$selector.IsEnabled -or $selector.Items.Count -ne 2) { throw "$locale single language" }
        $populate.Invoke($null,@($selector,$codes,$true,'spanish'))
        if ($selector.Items.Count -ne 3 -or $selector.SelectedValue -ne 'spanish') { throw "$locale installed language" }
        $report = $type.GetMethod('DoctorReport',$static)
        $checks = [Newtonsoft.Json.Linq.JArray]::Parse('[{"category":"steam_login","name":"private","message":"private","hint":"private","result":"fail","latency_ms":34},{"category":"private","result":"skip"}]')
        $display = $report.Invoke($null,@('0.6.2',$checks,$false))
        $summary = $report.Invoke($null,@('0.6.2',$checks,$true))
        if (!$display.Contains($dict['LOCAureliaSteamResult_fail']) -or !$display.Contains('private')) { throw "$locale details" }
        if ($summary.Contains('private') -or !$summary.Contains('steam_login   34 ms')) { throw "$locale report privacy" }
        $err = $type.GetMethod('CommandError',$static)
        $denied = $err.Invoke($null,@(1,("{0}{1}{2}" -f '{"event":"progress"}', [Environment]::NewLine, '{"error":"denied","type":"access_denied"}')))
        if (!$denied.Message.StartsWith($dict['LOCAureliaSteamDenied'])) { throw "$locale access_denied" }
        foreach ($code in 75,77,80,81,82,85,86,89) {
            $failure = $err.Invoke($null,@($code,'details'))
            if ($failure.Message.StartsWith('Aurelia (') -or !$failure.Message.Contains('details')) { throw "$locale error $code" }
        }
        $method = $type.GetMethod('DestinationTable',$static)
        $list = [Activator]::CreateInstance($method.GetParameters()[0].ParameterType)
        $grid = $method.Invoke($null,(,$list))
        if ($grid.Columns[2].Header -cne $dict['LOCAureliaSteamRequired']) { throw "$locale header" }
        $progress = [Activator]::CreateInstance($type.GetNestedType('TransferProgress','NonPublic'),$true)
        $progress.Estimate = 800
        [void]$progress.Read('{"event":"progress","state":"preparing","total_bytes":5000,"fetch_bytes":0}')
        if ($progress.DisplaySize -ne 800) { throw "$locale lost estimate" }
        if (!$progress.Read('{"event":"progress","state":"verifying","percent":42}') -or
            $progress.Description($true) -cne $dict['LOCAureliaSteamVerifying'] -or $progress.Percent -ne 42) { throw "$locale verifying" }
        if (!$progress.Read('{"event":"progress","state":"downloading","bytes_downloaded":1048576,"fetch_bytes":2097152}')) { throw 'progress' }
        if ($progress.DisplaySize -ne 2097152) { throw "$locale fetch bytes" }
        if ($progress.Description() -cne [string]::Format($dict['LOCAureliaSteamDownload'],1,2)) { throw "$locale download" }
        $parse = $type.GetNestedType('ReleaseNumber','NonPublic').GetMethod('Parse',$static)
        $release = $type.GetNestedType('ReleaseComparison','NonPublic')
        $r = [Activator]::CreateInstance($release,$true)
        $release.GetField('Installed',$instance).SetValue($r,$parse.Invoke($null,@('0.4.4',$false)))
        $release.GetField('Latest',$instance).SetValue($r,$parse.Invoke($null,@('v0.5.0',$false)))
        $notice = $release.GetMethod('CreateNotification',$instance).Invoke($r,@('Pirulazul/Playnite-Aurelia',[Action]{}))
        if (!$notice.Text.EndsWith($dict['LOCAureliaSteamClickInstall'])) { throw "$locale notice" }
        Write-Output "$locale $($dict.Count) OK - $($notice.Text)"
    }
} finally { $package.Dispose() }
