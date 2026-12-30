using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Playnite.SDK;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private readonly SettingsEditor settings;

        public override ISettings GetSettings(bool firstRunSettings) { return settings; }

        private static StackPanel SettingsPage(TabControl tabs, string key)
        {
            var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
            var scroll = new ScrollViewer {
                Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            tabs.Items.Add(new TabItem { Header = Loc.Text(key), Content = scroll });
            return panel;
        }

        private static TextBlock SettingsText(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 6), VerticalAlignment = VerticalAlignment.Center };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }

        private static void Section(StackPanel panel, string key)
        {
            var heading = SettingsText(Loc.Text(key));
            heading.FontSize = 16;
            heading.FontWeight = FontWeights.SemiBold;
            heading.Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 14, 0, 3);
            var border = new Border { Child = heading, BorderThickness = new Thickness(0, 0, 0, 1),
                Margin = new Thickness(0, 0, 0, 6) };
            border.SetResourceReference(Border.BorderBrushProperty, "NormalBorderBrush");
            panel.Children.Add(border);
        }

        private static Button SettingsButton(string key)
        {
            return new Button { Content = Loc.Text(key), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
        }

        private Binding EditSetting(string property)
        {
            return new Binding(property) { Source = settings, Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
        }

        private CheckBox SettingCheck(StackPanel panel, string key, string property)
        {
            var check = new CheckBox { Content = Loc.Text(key), Margin = new Thickness(0, 6, 0, 6) };
            check.SetBinding(CheckBox.IsCheckedProperty, EditSetting(property));
            panel.Children.Add(check);
            return check;
        }

        private static void SettingRow(StackPanel panel, string key, FrameworkElement control)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 4) };
            row.Children.Add(new Label { Target = control, Content = Loc.Text(key),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Padding = new Thickness(0, 4, 0, 4) });
            row.Children.Add(control);
            panel.Children.Add(row);
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            var tabs = new TabControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
            var general = SettingsPage(tabs, "SettingsGeneral");
            var downloads = SettingsPage(tabs, "SettingsDownloads");
            var launch = SettingsPage(tabs, "SettingsLaunch");
            var advanced = SettingsPage(tabs, "SettingsAdvanced");
            var diagnostics = SettingsPage(tabs, "SettingsDiagnostics");

            var path = new TextBox { IsReadOnly = true, Text = settings.SelectedExecutable ?? Executable(false) ?? "",
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            var browse = SettingsButton("Browse");
            AddAccountSettings(general, path, browse);
            Section(general, "SettingsImport");
            SettingCheck(general, "ImportLicensed", "ImportLicensedGames");
            general.Children.Add(SettingsText(Loc.Text("ImportLicensedHelp")));
            var migrate = SettingsButton("Migrate");
            migrate.Click += (_, __) => MigrateSteam();
            general.Children.Add(migrate);
            AddUpdateSettings(general);

            Section(downloads, "SettingsInstall");
            SettingCheck(downloads, "SelectLicensedDlc", "SelectLicensedDlc");
            var unattended = SettingCheck(downloads, "UnattendedInstall", "UnattendedInstall");
            downloads.Children.Add(SettingsText(Loc.Text("UnattendedHelp")));
            var folders = new List<InstallDestination>();
            try { folders.AddRange(SteamFolders.Libraries().Select(p => new InstallDestination(p))); }
            catch (IOException) { }
            var library = DestinationTable(folders);
            // There is no game-specific disk requirement in the settings view.
            library.Columns.RemoveAt(2);
            library.MaxHeight = 310;
            library.MinHeight = 76;
            library.Margin = new Thickness(0, 4, 0, 0);
            library.SetBinding(UIElement.IsEnabledProperty, new Binding("IsChecked") { Source = unattended });
            library.SelectedItem = folders.FirstOrDefault(d =>
                string.Equals(d.Library, settings.Library, StringComparison.OrdinalIgnoreCase));
            library.SelectionChanged += (_, __) => {
                var selected = library.SelectedItem as InstallDestination;
                settings.Library = selected == null ? "" : selected.Library;
            };
            downloads.Children.Add(new Label { Target = library, Content = Loc.Text("Library"), Padding = new Thickness(0, 8, 0, 4) });
            downloads.Children.Add(library);
            if (folders.Count == 0) downloads.Children.Add(SettingsText(Loc.Text("NoLibrary")));
            else if (library.SelectedItem == null && !string.IsNullOrEmpty(settings.Library))
                downloads.Children.Add(SettingsText(Loc.Text("Reconnect")));

            var launcher = new ComboBox { ItemsSource = new[] { "Steam", "Aurelia" }, MinWidth = 150 };
            launcher.SetBinding(ComboBox.SelectedIndexProperty, EditSetting("Launcher"));
            SettingRow(launch, "Launcher", launcher);
            var silent = SettingCheck(launch, "Silent", "SilentSteam");
            silent.IsEnabled = launcher.SelectedIndex == 0;
            launcher.SelectionChanged += (_, __) => silent.IsEnabled = launcher.SelectedIndex == 0;
            Section(launch, "SettingsShutdown");
            launch.Children.Add(SettingsText(Loc.Text("ShutdownHelp")));

            Section(advanced, "Executable");
            var fileRow = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            fileRow.Children.Add(browse);
            fileRow.Children.Add(path);
            advanced.Children.Add(fileRow);
            AddDiagnosticsSettings(diagnostics, path, library, unattended);
            tabs.SelectedIndex = 0;
            return new UserControl { Content = tabs, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
        }

        internal static string AccountLabel(string json)
        {
            var account = JObject.Parse(json);
            string display = ((string)account["persona_name"] ?? "").Trim();
            string login = ((string)account["account_name"] ?? "").Trim();
            if (display.Length != 0 && login.Length != 0) return display + " (" + login + ")";
            if (display.Length != 0) return display;
            if (login.Length != 0) return login;
            throw new InvalidDataException();
        }

        private string ReadAccount(string exe)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                try { return AccountLabel(RunJson(exe, "--json account", null, limit.Token, null)); }
                catch (SignInRequiredException) { return null; }
            }
        }

        private void AddAccountSettings(StackPanel panel, TextBox path, Button browse)
        {
            Section(panel, "SettingsAccount");
            var row = new WrapPanel();
            var login = SettingsButton("Login");
            var status = SettingsText("");
            row.Children.Add(login);
            row.Children.Add(status);
            panel.Children.Add(row);
            string account = null;
            bool busy = false, retry = false;
            Func<bool> select = () => {
                string selected = BrowseExecutable();
                if (string.IsNullOrEmpty(selected)) return false;
                settings.SelectedExecutable = path.Text = selected;
                account = null;
                retry = false;
                status.Text = "";
                login.Content = Loc.Text("Login");
                return true;
            };
            browse.Click += (_, __) => select();
            Func<bool, Task> refresh = async interact => {
                if (busy) return;
                busy = true;
                login.IsEnabled = browse.IsEnabled = false;
                try
                {
                    if (!File.Exists(path.Text))
                    {
                        if (!interact || !select()) return;
                        interact = false;
                    }
                    string exe = path.Text;
                    if (interact && !retry)
                    {
                        if (account == null)
                        {
                            status.Text = Loc.Text("CompleteLogin");
                            using (var process = StartLogin(exe))
                                await Task.Run(() => process.WaitForExit());
                        }
                        else
                        {
                            if (PlayniteApi.Dialogs.ShowMessage(Loc.Text("ConfirmLogout", account), Loc.Text("PluginRow"),
                                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                            status.Text = Loc.Text("CheckingAccount");
                            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
                            {
                                limit.CancelAfter(TimeSpan.FromSeconds(15));
                                await Task.Run(() => RunJson(exe, "--json logout", null, limit.Token, null));
                            }
                            account = null;
                            status.Text = "";
                            login.Content = Loc.Text("Login");
                            return;
                        }
                    }
                    status.Text = Loc.Text("CheckingAccount");
                    account = await Task.Run(() => ReadAccount(exe));
                    retry = false;
                    login.Content = Loc.Text(account == null ? "Login" : "Logout");
                    status.Text = account == null ? "" : Loc.Text("SignedInAs", account);
                }
                catch (Exception)
                {
                    // Do not display raw account JSON or treat a network failure as a logout.
                    retry = true;
                    login.Content = Loc.Text("RetryAccount");
                    status.Text = Loc.Text("AccountError");
                }
                finally
                {
                    busy = false;
                    login.IsEnabled = browse.IsEnabled = true;
                }
            };
            panel.Loaded += async (_, __) => await refresh(false);
            login.Click += async (_, __) => await refresh(true);
        }

        private ComboBox FrequencyRow(StackPanel panel, string label, string property)
        {
            var frequencies = new[] { "AtStartup", "Daily", "Weekly", "Monthly", "Quarterly", "HalfYear", "ManualOnly" };
            var selector = new ComboBox { Name = property, MinWidth = 205,
                ItemsSource = frequencies.Select(key => Loc.Text(key)).ToArray(), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0) };
            selector.SetBinding(ComboBox.SelectedIndexProperty, EditSetting(property));
            var row = new WrapPanel();
            row.Children.Add(new Label { Target = selector, Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, Width = 210, VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0, 0, 8, 0) });
            row.Children.Add(selector);
            row.Margin = new Thickness(0, 4, 0, 4);
            panel.Children.Add(row);
            return selector;
        }

        private void AddUpdateSettings(StackPanel general)
        {
            Section(general, "SettingsUpdates");
            FrequencyRow(general, "Aurelia", "ClientFrequency");
            var pluginFrequency = FrequencyRow(general, Loc.Text("PluginRow"), "PluginFrequency");
            FrequencyRow(general, Loc.Text("SettingsGames"), "GameFrequency");
            var action = new ComboBox { Name = "PluginUpdateAction",
                ItemsSource = new[] { Loc.Text("Off"), Loc.Text("Detect"), Loc.Text("DetectInstall") },
                VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.Text("PluginHelp") };
            action.SetBinding(ComboBox.SelectedIndexProperty, EditSetting("PluginUpdateAction"));
            pluginFrequency.IsEnabled = action.SelectedIndex != 0;
            action.SelectionChanged += (_, __) => pluginFrequency.IsEnabled = action.SelectedIndex != 0;
            SettingRow(general, "PluginAction", action);
            SettingCheck(general, "AutoGames", "Enabled");
        }

        private async Task CompareFromSettings(TextBox path, Button compare, TextBlock status)
        {
            string selected = path.Text;
            if (!File.Exists(selected)) { status.Text = Loc.Text("MissingExe"); return; }
            compare.IsEnabled = false;
            status.Text = Loc.Text("CheckingVersions");
            try {
                string message = await Task.Run(() => CompareRelease(selected));
                if (path.Text == selected)
                {
                    status.Text = message;
                    if (selected == Executable(false)) RecordCheck(ClientRepo);
                }
            }
            catch (Exception ex) { if (path.Text == selected) status.Text = ex.GetBaseException().Message; }
            finally { compare.IsEnabled = true; }
        }

        private static TextBox InfoRow(StackPanel panel, string label, string value, Button check = null)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var caption = SettingsText(label);
            caption.Margin = new Thickness(0, 0, 10, 0);
            var field = new TextBox { IsReadOnly = true, Text = value, VerticalContentAlignment = VerticalAlignment.Center };
            Grid.SetColumn(field, 1);
            row.Children.Add(caption);
            row.Children.Add(field);
            if (check != null)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(check, 2);
                check.Margin = new Thickness(10, 0, 0, 0);
                row.Children.Add(check);
            }
            panel.Children.Add(row);
            return field;
        }

        private void AddVersionSettings(StackPanel panel, TextBox path)
        {
            var client = SettingsButton("CheckNow");
            var plugin = SettingsButton("CheckNow");
            var status = SettingsText("");
            var pluginStatus = SettingsText("");
            InfoRow(panel, Loc.Text("PluginRow"), typeof(AureliaPlugin).Assembly.GetName().Version.ToString(3), plugin);
            pluginStatus.Visibility = Visibility.Collapsed;
            panel.Children.Add(pluginStatus);
            var version = InfoRow(panel, "Aurelia", Loc.Text("Unavailable"), client);
            status.Visibility = Visibility.Collapsed;
            panel.Children.Add(status);
            string loadedPath = null;
            Func<Task> loadVersion = async () => {
                string selected = path.Text;
                if (!File.Exists(selected)) { version.Text = Loc.Text("MissingExe"); loadedPath = null; return; }
                if (loadedPath == selected) return;
                loadedPath = selected;
                version.Text = Loc.Text("Calculating");
                try
                {
                    var value = await Task.Run(() => ReadClientVersion(selected));
                    if (path.Text == selected) version.Text = value.Label;
                }
                catch (Exception ex)
                {
                    if (path.Text == selected) { version.Text = ex.GetBaseException().Message; loadedPath = null; }
                }
            };
            panel.Loaded += async (_, __) => await loadVersion();
            path.TextChanged += async (_, __) => {
                loadedPath = null;
                status.Visibility = Visibility.Collapsed;
                if (panel.IsLoaded) await loadVersion();
            };
            client.Click += async (_, __) => {
                status.Visibility = Visibility.Visible;
                await CompareFromSettings(path, client, status);
            };
            plugin.Click += (_, __) => {
                plugin.IsEnabled = false;
                pluginStatus.Visibility = Visibility.Visible;
                pluginStatus.Text = Loc.Text("CheckingGitHub");
                CheckRelease(PluginRepo, message => {
                    pluginStatus.Text = message;
                    plugin.IsEnabled = true;
                }, settings.PluginUpdateAction == 2);
            };
        }

        private void AddDiagnosticsSettings(StackPanel panel, TextBox path, DataGrid library, CheckBox unattended)
        {
            var info = PlayniteApi == null ? null : PlayniteApi.ApplicationInfo;
            InfoRow(panel, "Playnite", info == null ? Loc.Text("Unavailable") : info.ApplicationVersion.ToString());
            AddVersionSettings(panel, path);
            var binary = InfoRow(panel, Loc.Text("Executable"), "");
            binary.SetBinding(TextBox.TextProperty, new Binding("Text") { Source = path, Mode = BindingMode.OneWay });
            var folder = InfoRow(panel, Loc.Text("Library"), "");
            Action showDestination = () => {
                var selected = library.SelectedItem as InstallDestination;
                folder.Text = unattended.IsChecked != true ? Loc.Text("Ask") :
                    selected == null ? Loc.Text("Unavailable") : selected.DirectoryName;
            };
            library.SelectionChanged += (_, __) => showDestination();
            unattended.Checked += (_, __) => showDestination();
            unattended.Unchecked += (_, __) => showDestination();
            showDestination();

            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            var doctor = SettingsButton("Doctor");
            var status = SettingsText("");
            buttons.Children.Add(doctor);
            panel.Children.Add(buttons);
            panel.Children.Add(status);
            doctor.Click += (_, __) => {
                if (!File.Exists(path.Text)) { status.Text = Loc.Text("MissingExe"); return; }
                ShowDoctor(path.Text);
            };
            path.TextChanged += (_, __) => status.Text = "";
        }

        public sealed class SettingsEditor : ISettings
        {
            private readonly AureliaPlugin plugin;
            public int ClientFrequency { get; set; }
            public int PluginFrequency { get; set; }
            public int GameFrequency { get; set; }
            public bool SelectLicensedDlc { get; set; }
            public bool Enabled { get; set; }
            public bool ImportLicensedGames { get; set; }
            public int PluginUpdateAction { get; set; }
            public bool SilentSteam { get; set; }
            public int Launcher { get; set; }
            public bool UnattendedInstall { get; set; }
            public string Library { get; set; }
            public string SelectedExecutable { get; set; }
            internal SettingsEditor(AureliaPlugin plugin) { this.plugin = plugin; BeginEdit(); }
            public void BeginEdit()
            {
                SelectLicensedDlc = plugin.options.SelectLicensedDlc;
                ClientFrequency = plugin.options.ClientFrequency;
                PluginFrequency = plugin.options.PluginFrequency;
                GameFrequency = plugin.options.GameFrequency;
                Enabled = plugin.options.AutomaticUpdates;
                ImportLicensedGames = plugin.options.ImportLicensedGames;
                PluginUpdateAction = !plugin.options.CheckPluginUpdates ? 0 : plugin.options.InstallPluginOnClick ? 2 : 1;
                SilentSteam = plugin.options.SilentSteam;
                SelectedExecutable = plugin.options.Executable;
                Launcher = plugin.options.LaunchWithAurelia ? 1 : 0;
                UnattendedInstall = plugin.options.UnattendedInstall;
                Library = plugin.options.DefaultLibrary ?? string.Empty;
            }
            public void CancelEdit() { BeginEdit(); }
            public bool VerifySettings(out List<string> errors)
            {
                errors = new List<string>();
                if (UnattendedInstall && (string.IsNullOrEmpty(Library) || !Directory.Exists(Path.Combine(Library, "steamapps"))))
                    errors.Add(Loc.Text("SelectLibrary"));
                if (Enabled && plugin.Manager == null)
                    errors.Add(Loc.Text("EnableUpdates"));
                if ((Enabled || Launcher == 1) && !File.Exists(SelectedExecutable ?? plugin.Executable(false)))
                    errors.Add(Loc.Text("ChooseExe"));
                return errors.Count == 0;
            }
            public void EndEdit()
            {
                plugin.options.Executable = SelectedExecutable;
                plugin.options.LaunchWithAurelia = Launcher == 1;
                plugin.options.UnattendedInstall = UnattendedInstall;
                plugin.options.DefaultLibrary = string.IsNullOrEmpty(Library) ? null : Library;
                plugin.options.SelectLicensedDlc = SelectLicensedDlc;
                plugin.options.ClientFrequency = ClientFrequency;
                plugin.options.PluginFrequency = PluginFrequency;
                plugin.options.GameFrequency = GameFrequency;
                plugin.options.AutomaticUpdates = Enabled;
                plugin.options.ImportLicensedGames = ImportLicensedGames;
                plugin.options.CheckPluginUpdates = PluginUpdateAction != 0;
                plugin.options.InstallPluginOnClick = PluginUpdateAction == 2;
                plugin.options.SilentSteam = SilentSteam;
                plugin.SavePluginSettings(plugin.options);
            }
        }
    }
}

