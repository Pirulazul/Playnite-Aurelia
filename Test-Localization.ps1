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
    $client = [Activator]::CreateInstance($type.GetNestedType('SteamClient','NonPublic'),$instance,$null,@([Func[bool]]{ $false }),$null)
    $type.GetField('steamClient',$instance).SetValue($plugin,$client)
    $expectedIcon = Join-Path $PSScriptRoot 'dist\extension\icon.png'
    if ($plugin.LibraryIcon -ne $expectedIcon -or $plugin.Client.Icon -ne $expectedIcon) { throw 'Library or client menu icon' }
    $iconFile = $package.GetEntry('icon.png')
    if (!$iconFile -or $iconFile.Length -ne (Get-Item $expectedIcon).Length) { throw 'Missing menu icon in package' }
    $image = [Windows.Media.Imaging.BitmapFrame]::Create([Uri]::new($plugin.LibraryIcon))
    if ($image.PixelWidth -lt 16 -or $image.PixelHeight -lt 16) { throw 'Invalid menu icon' }
    Write-Output "Library and client menu icons OK ($($image.PixelWidth)x$($image.PixelHeight))"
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
        $tabs = $view.Content
        $pages = 'General','Downloads','Launch','Advanced','Diagnostics'
        if ($tabs.Items.Count -ne 5 -or $tabs.SelectedIndex -ne 0) { throw "$locale tabs" }
        for ($i=0; $i -lt $pages.Count; $i++) {
            $tabs.SelectedIndex = $i
            if ($tabs.SelectedItem.Header -cne $dict['LOCAureliaSteamSettings' + $pages[$i]]) { throw "$locale tab $i" }
            $view.Measure([Windows.Size]::new(740,480))
            $view.Arrange([Windows.Rect]::new(0,0,740,480))
            $view.UpdateLayout()
        }
        $controls = $tabs.Items[0].Content.Content.Children
        $downloads = $tabs.Items[1].Content.Content.Children
        $folders = $downloads | Where-Object { $_ -is [Windows.Controls.DataGrid] }
        $unattended = @($downloads | Where-Object { $_ -is [Windows.Controls.CheckBox] })[1]
        if ($unattended.IsChecked -or $folders.IsEnabled -or $folders.Columns.Count -ne 3) { throw "$locale manual default" }
        if ($folders.Columns[2].Header -cne $dict['LOCAureliaSteamAvailable']) { throw "$locale free space" }
        $unattended.IsChecked = $true
        if (!$folders.IsEnabled -or !$editor.UnattendedInstall) { throw "$locale unattended binding" }
        if ($folders.Items.Count) {
            $folders.SelectedIndex = 0
            if (!$editor.Library) { throw "$locale library selection" }
        }
        $unattended.IsChecked = $false
        if ($folders.IsEnabled -or $editor.UnattendedInstall) { throw "$locale disable unattended" }
        $dlcCheck = @($downloads | Where-Object { $_ -is [Windows.Controls.CheckBox] })[0]
        if (!$dlcCheck.IsChecked) { throw "$locale default DLC preference" }
        $dlcCheck.IsChecked = $false
        if ($editor.SelectLicensedDlc) { throw "$locale DLC binding" }
        $launch = $tabs.Items[2].Content.Content.Children
        $launch[0].Children[1].SelectedIndex = 1
        if ($launch[1].IsEnabled -or $editor.Launcher -ne 1) { throw "$locale launcher" }
        $launch[0].Children[1].SelectedIndex = 0
        if (!$launch[1].IsEnabled) { throw "$locale silent Steam" }
        $selectors = @($controls | Where-Object { $_ -is [Windows.Controls.WrapPanel] } | ForEach-Object { $_.Children } | Where-Object { $_ -is [Windows.Controls.ComboBox] })
        if ($selectors.Count -ne 4) { throw "$locale update selectors" }
        $manualButtons = @($controls | Where-Object { $_ -is [Windows.Controls.WrapPanel] } | ForEach-Object { $_.Children } |
            Where-Object { $_ -is [Windows.Controls.Button] -and $_.Content -ceq $dict['LOCAureliaSteamCheckNow'] })
        if ($manualButtons.Count) { throw "$locale manual checks in General" }
        if (@($tabs.Items[3].Content.Content.Children | Where-Object { $_ -is [Windows.Controls.Grid] }).Count) { throw "$locale version rows in Advanced" }
        $rows = @($tabs.Items[4].Content.Content.Children | Where-Object { $_ -is [Windows.Controls.Grid] -and $_.Children.Count -eq 3 })
        if ($rows.Count -ne 2 -or $rows[0].Children[1].Text -ne $version -or $rows[1].Children[0].Text -cne 'Aurelia') { throw "$locale diagnostic version rows" }
        $pluginLabel = 'Plugin Aurelia (Steam)'
        if ($plugin.Name -cne 'Aurelia (Steam)' -or $rows[0].Children[0].Text -cne $pluginLabel) { throw "$locale plugin name" }
        $frequencyRows = @($controls | Where-Object { $_ -is [Windows.Controls.WrapPanel] -and $_.Children[1].Name -eq 'PluginFrequency' })
        if ($frequencyRows.Count -ne 1 -or $frequencyRows[0].Children[0].Content.Text -cne $pluginLabel) { throw "$locale plugin frequency label" }
        foreach ($row in $rows) {
            if ($row.Children[2].Content -cne $dict['LOCAureliaSteamCheckNow'] -or
                [Windows.Controls.Grid]::GetColumn($row.Children[2]) -ne 2) { throw "$locale version check" }
        }
        $action = $selectors[3]
        foreach ($i in 0,1,2) {
            if ($selectors[$i].Items.Count -ne 7 -or $selectors[$i].SelectedIndex -ne 0) { throw "$locale schedules" }
            $selectors[$i].SelectedIndex = $i + 2
        }
        if ($editor.ClientFrequency -ne 2 -or $editor.PluginFrequency -ne 3 -or $editor.GameFrequency -ne 4) { throw "$locale independent schedules" }
        $auto = @($controls | Where-Object { $_ -is [Windows.Controls.CheckBox] -and $_.Content -ceq $dict['LOCAureliaSteamAutoGames'] })
        if ($auto.Count -ne 1) { throw "$locale auto game updates" }
        if ($action.SelectedIndex -ne 1) { throw "$locale update action" }
        $action.SelectedIndex = 0
        if ($selectors[1].IsEnabled) { throw "$locale plugin checks off" }
        $action.SelectedIndex = 2
        if (!$selectors[1].IsEnabled) { throw "$locale plugin checks enabled" }
        if ($editor.PluginUpdateAction -ne 2) { throw "$locale updates binding" }
        $license = @($controls | Where-Object { $_ -is [Windows.Controls.CheckBox] -and $_.Content -ceq $dict['LOCAureliaSteamImportLicensed'] })
        if ($license.Count -ne 1 -or $license[0].IsChecked) { throw "$locale licence checkbox" }
        $license[0].IsChecked = $true
        if (!$editor.ImportLicensedGames) { throw "$locale licence binding" }
        $unattended.IsChecked = $true
        $editor.CancelEdit()
        if ($editor.UnattendedInstall) { throw "$locale cancel unattended" }
        if ($editor.ClientFrequency -or $editor.GameFrequency -or $editor.PluginFrequency) { throw "$locale cancel schedules" }
        if (!$editor.SelectLicensedDlc -or $editor.PluginUpdateAction -ne 1 -or $editor.ImportLicensedGames) { throw "$locale cancel" }
        $menu = @($plugin.GetMainMenuItems($null))
        if ($menu[0].Description -cne $dict['LOCAureliaSteamCheckUpdates'] -or $menu[0].Icon -cne 'UpdateDbIcon' -or $menu[0].MenuSection -cne ('@' + $plugin.Name)) { throw "$locale menu" }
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
        if (!$summary.StartsWith($pluginLabel) -or $summary.Contains('private') -or !$summary.Contains('steam_login   34 ms')) { throw "$locale report privacy" }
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
    # Exercise the WPF countdown without showing a window or invoking Aurelia.
    $timerType = $type.GetNestedType('InstallCountdown','NonPublic')
    $ready = $timerType.GetMethod('PreviewReady',$instance)
    $start = [Windows.Window].GetMethod('OnContentRendered',$instance)
    $timers = @{}
    $labels = @{}
    $confirmed = [Collections.Generic.List[string]]::new()
    foreach ($case in 'ready','clicked','blocked','slow') {
        $window = [Windows.Window]::new()
        $label = [Windows.Controls.TextBlock]::new()
        $callback = [Action]{ $confirmed.Add($case) }.GetNewClosure()
        $timer = [Activator]::CreateInstance($timerType,$instance,$null,@($window,$label,$callback),$null)
        $timers[$case] = $timer
        $labels[$case] = $label
        $start.Invoke($window,@([EventArgs]::Empty))
        if ($case -eq 'clicked') {
            $click = [Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
            $click.RoutedEvent = [Windows.UIElement]::PreviewMouseDownEvent
            $window.RaiseEvent($click)
            if ($click.Handled -or $label.Visibility -ne 'Collapsed') { throw 'Countdown consumed click' }
        }
        if ($case -ne 'slow') { $ready.Invoke($timer,@(($case -ne 'blocked'))) }
    }
    function Wait-SettingsDispatcher([int]$ms) {
        $frame = [Windows.Threading.DispatcherFrame]::new()
        $stop = [Windows.Threading.DispatcherTimer]::new()
        $stop.Interval = [TimeSpan]::FromMilliseconds($ms)
        $stop.add_Tick({ $frame.Continue = $false })
        $stop.Start()
        try { [Windows.Threading.Dispatcher]::PushFrame($frame) } finally { $stop.Stop() }
    }
    Wait-SettingsDispatcher 4200
    if ($confirmed.Count) { throw 'Premature unattended install' }
    Wait-SettingsDispatcher 1200
    if (($confirmed -join ',') -ne 'ready' -or $labels.slow.Text -ne $dict['LOCAureliaSteamInstallWaiting']) { throw 'Countdown readiness' }
    $ready.Invoke($timers.slow,@($true))
    Wait-SettingsDispatcher 300
    if (($confirmed -join ',') -ne 'ready,slow') { throw 'Late preview or cancelled timer' }
    Write-Output 'Unattended install countdown OK'
} finally { $package.Dispose() }
