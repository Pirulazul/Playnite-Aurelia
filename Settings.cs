using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            var check = new CheckBox { Content = Loc.Text("AutoGames") };
            check.SetBinding(CheckBox.IsCheckedProperty, new Binding("Enabled") {
                Source = settings, Mode = BindingMode.TwoWay });
            var panel = new StackPanel { Margin = new Thickness(12) };
            AddExecutableSettings(panel);
            panel.Children.Add(new TextBlock { Text = Loc.Text("Launcher") });
            var launcher = new ComboBox { ItemsSource = new[] { "Steam", "Aurelia" }, Margin = new Thickness(0, 4, 0, 12) };
            launcher.SetBinding(ComboBox.SelectedIndexProperty, new Binding("Launcher") { Source = settings, Mode = BindingMode.TwoWay });
            panel.Children.Add(launcher);
            var silent = new CheckBox { Content = Loc.Text("Silent"), Margin = new Thickness(0, 0, 0, 12) };
            silent.SetBinding(CheckBox.IsCheckedProperty, new Binding("SilentSteam") { Source = settings, Mode = BindingMode.TwoWay });
            silent.IsEnabled = launcher.SelectedIndex == 0;
            launcher.SelectionChanged += (_, __) => silent.IsEnabled = launcher.SelectedIndex == 0;
            panel.Children.Add(silent);
            panel.Children.Add(new TextBlock { Text = Loc.Text("Library") });
            var folders = new List<string> { string.Empty };
            try { folders.AddRange(SteamFolders.Libraries()); } catch (IOException) { }
            if (!folders.Contains(settings.Library)) folders.Add(settings.Library);
            var library = new ComboBox {
                ItemsSource = folders.Select(path => new { Path = path, Label = path == "" ? Loc.Text("Ask") : path }).ToList(),
                DisplayMemberPath = "Label", SelectedValuePath = "Path", Margin = new Thickness(0, 4, 0, 12)
            };
            library.SetBinding(ComboBox.SelectedValueProperty, new Binding("Library") { Source = settings, Mode = BindingMode.TwoWay });
            panel.Children.Add(library);
            panel.Children.Add(check);
            var licenses = new CheckBox { Content = Loc.Text("ImportLicensed"), Margin = new Thickness(0, 8, 0, 0) };
            licenses.SetBinding(CheckBox.IsCheckedProperty, new Binding("ImportLicensedGames") {
                Source = settings, Mode = BindingMode.TwoWay });
            panel.Children.Add(licenses);
            panel.Children.Add(new TextBlock { Text = Loc.Text("ImportLicensedHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            panel.Children.Add(new TextBlock {
                Text = Loc.Text("GamesHelp"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            var updates = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            var action = new ComboBox {
                ItemsSource = new[] { Loc.Text("Off"), Loc.Text("Detect"), Loc.Text("DetectInstall") },
                VerticalAlignment = VerticalAlignment.Center
            };
            action.SetBinding(ComboBox.SelectedIndexProperty, new Binding("PluginUpdateAction") { Source = settings, Mode = BindingMode.TwoWay });
            var manual = new Button { Content = Loc.Text("CheckPlugin"), HorizontalAlignment = HorizontalAlignment.Left };
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            manual.Click += (_, __) => {
                manual.IsEnabled = false;
                result.Text = Loc.Text("CheckingGitHub");
                CheckRelease(PluginRepo, message => {
                    result.Text = message;
                    manual.IsEnabled = true;
                }, settings.PluginUpdateAction == 2);
            };
            updates.Children.Add(manual);
            updates.Children.Add(new Label { Content = Loc.Text("DefaultAction"), Target = action, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            updates.Children.Add(action);
            panel.Children.Add(updates);
            panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                Text = Loc.Text("PluginHelp") });
            panel.Children.Add(result);
            var migrate = new Button { Content = Loc.Text("Migrate"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 8) };
            migrate.Click += (_, __) => MigrateSteam();
            panel.Children.Add(migrate);
            panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Loc.Text("ShutdownHelp") });
            return new UserControl { Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        }

        private void AddExecutableSettings(StackPanel panel)
        {
            panel.Children.Add(new TextBlock { Text = Loc.Text("Executable") });
            var path = new TextBox { IsReadOnly = true, Text = settings.SelectedExecutable ?? Executable(false) ?? "",
                Margin = new Thickness(0, 4, 0, 4) };
            panel.Children.Add(path);
            var buttons = new WrapPanel();
            var browse = new Button { Content = Loc.Text("Browse"), Margin = new Thickness(0, 0, 8, 0) };
            var compare = new Button { Content = Loc.Text("Compare") };
            var login = new Button { Content = Loc.Text("Login"), Margin = new Thickness(0, 0, 8, 0) };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) };
            browse.Click += (_, __) => {
                string selected = BrowseExecutable();
                if (string.IsNullOrEmpty(selected)) return;
                settings.SelectedExecutable = selected;
                path.Text = selected;
                status.Text = "";
            };
            login.Click += (_, __) => {
                try {
                    StartLogin(path.Text);
                    status.Text = Loc.Text("CompleteLogin");
                }
                catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
            };
            compare.Click += async (_, __) => {
                string selected = path.Text;
                if (!File.Exists(selected)) { status.Text = Loc.Text("MissingExe"); return; }
                browse.IsEnabled = compare.IsEnabled = login.IsEnabled = false;
                status.Text = Loc.Text("CheckingVersions");
                try { status.Text = await Task.Run(() => CompareRelease(selected)); }
                catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
                finally { browse.IsEnabled = compare.IsEnabled = login.IsEnabled = true; }
            };
            buttons.Children.Add(browse);
            buttons.Children.Add(login);
            buttons.Children.Add(compare);
            var doctor = new Button { Content = Loc.Text("Doctor"), Margin = new Thickness(8, 0, 0, 0) };
            doctor.Click += (_, __) => ShowDoctor(path.Text);
            buttons.Children.Add(doctor);
            panel.Children.Add(buttons);
            panel.Children.Add(status);
        }

        public sealed class SettingsEditor : ISettings
        {
            private readonly AureliaPlugin plugin;
            public bool Enabled { get; set; }
            public bool ImportLicensedGames { get; set; }
            public int PluginUpdateAction { get; set; }
            public bool SilentSteam { get; set; }
            public int Launcher { get; set; }
            public string Library { get; set; }
            public string SelectedExecutable { get; set; }
            internal SettingsEditor(AureliaPlugin plugin) { this.plugin = plugin; BeginEdit(); }
            public void BeginEdit()
            {
                Enabled = plugin.options.AutomaticUpdates;
                ImportLicensedGames = plugin.options.ImportLicensedGames;
                PluginUpdateAction = !plugin.options.CheckPluginUpdates ? 0 : plugin.options.InstallPluginOnClick ? 2 : 1;
                SilentSteam = plugin.options.SilentSteam;
                SelectedExecutable = plugin.options.Executable;
                Launcher = plugin.options.LaunchWithAurelia ? 1 : 0;
                Library = plugin.options.DefaultLibrary ?? string.Empty;
            }
            public void CancelEdit() { BeginEdit(); }
            public bool VerifySettings(out List<string> errors)
            {
                errors = new List<string>();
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
                plugin.options.DefaultLibrary = string.IsNullOrEmpty(Library) ? null : Library;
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

