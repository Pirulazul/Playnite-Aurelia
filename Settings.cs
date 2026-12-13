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
            var check = new CheckBox { Content = "Descargar automáticamente las actualizaciones de juegos" };
            check.SetBinding(CheckBox.IsCheckedProperty, new Binding("Enabled") {
                Source = settings, Mode = BindingMode.TwoWay });
            var panel = new StackPanel { Margin = new Thickness(12) };
            AddExecutableSettings(panel);
            panel.Children.Add(new TextBlock { Text = "Lanzar todos los juegos de esta integración con" });
            var launcher = new ComboBox { ItemsSource = new[] { "Steam", "Aurelia" }, Margin = new Thickness(0, 4, 0, 12) };
            launcher.SetBinding(ComboBox.SelectedIndexProperty, new Binding("Launcher") { Source = settings, Mode = BindingMode.TwoWay });
            panel.Children.Add(launcher);
            var silent = new CheckBox { Content = "Iniciar Steam en segundo plano al lanzar juegos (-silent)", Margin = new Thickness(0, 0, 0, 12) };
            silent.SetBinding(CheckBox.IsCheckedProperty, new Binding("SilentSteam") { Source = settings, Mode = BindingMode.TwoWay });
            silent.IsEnabled = launcher.SelectedIndex == 0;
            launcher.SelectionChanged += (_, __) => silent.IsEnabled = launcher.SelectedIndex == 0;
            panel.Children.Add(silent);
            panel.Children.Add(new TextBlock { Text = "Biblioteca de instalación predeterminada" });
            var folders = new List<string> { SettingsEditor.Ask };
            try { folders.AddRange(SteamFolders.Libraries()); } catch (IOException) { }
            if (!folders.Contains(settings.Library)) folders.Add(settings.Library);
            var library = new ComboBox { ItemsSource = folders, Margin = new Thickness(0, 4, 0, 12) };
            library.SetBinding(ComboBox.SelectedItemProperty, new Binding("Library") { Source = settings, Mode = BindingMode.TwoWay });
            panel.Children.Add(library);
            panel.Children.Add(check);
            panel.Children.Add(new TextBlock {
                Text = "Se buscan actualizaciones de juegos al iniciar Playnite y desde el menú Comprobar actualizaciones. Las descargas aparecen en Unified Download Manager.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            var updates = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            var action = new ComboBox {
                ItemsSource = new[] { "No detectar actualizaciones", "Detectar", "Detectar e instalar" },
                VerticalAlignment = VerticalAlignment.Center
            };
            action.SetBinding(ComboBox.SelectedIndexProperty, new Binding("PluginUpdateAction") { Source = settings, Mode = BindingMode.TwoWay });
            var manual = new Button { Content = "Comprobar actualizaciones del plugin", HorizontalAlignment = HorizontalAlignment.Left };
            var result = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            manual.Click += (_, __) => {
                manual.IsEnabled = false;
                result.Text = "Consultando GitHub…";
                CheckRelease(PluginRepo, message => {
                    result.Text = message;
                    manual.IsEnabled = true;
                }, settings.PluginUpdateAction == 2);
            };
            updates.Children.Add(manual);
            updates.Children.Add(new Label { Content = "Acción por defecto", Target = action, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            updates.Children.Add(action);
            panel.Children.Add(updates);
            panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
                Text = "La búsqueda manual siempre está disponible. Con «Detectar e instalar», pulsa la notificación para descargar el plugin y confirmar la instalación en Playnite." });
            panel.Children.Add(result);
            var migrate = new Button { Content = "Migrar las fichas de Steam a Aurelia (Steam)…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 8) };
            migrate.Click += (_, __) => MigrateSteam();
            panel.Children.Add(migrate);
            panel.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Para cerrar Steam al terminar una partida, selecciona Aurelia (Steam) en el cierre automático de clientes de Playnite y configura allí el tiempo de espera en segundos." });
            return new UserControl { Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        }

        private void AddExecutableSettings(StackPanel panel)
        {
            panel.Children.Add(new TextBlock { Text = "Ejecutable de Aurelia" });
            var path = new TextBox { IsReadOnly = true, Text = settings.SelectedExecutable ?? Executable(false) ?? "",
                Margin = new Thickness(0, 4, 0, 4) };
            panel.Children.Add(path);
            var buttons = new WrapPanel();
            var browse = new Button { Content = "Buscar ejecutable de Aurelia…", Margin = new Thickness(0, 0, 8, 0) };
            var compare = new Button { Content = "Comparar versión con GitHub" };
            var login = new Button { Content = "Iniciar sesión en Aurelia", Margin = new Thickness(0, 0, 8, 0) };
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
                    status.Text = "Completa el inicio de sesión en la ventana de Aurelia.";
                }
                catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
            };
            compare.Click += async (_, __) => {
                string selected = path.Text;
                if (!File.Exists(selected)) { status.Text = "Selecciona un ejecutable de Aurelia que exista."; return; }
                browse.IsEnabled = compare.IsEnabled = login.IsEnabled = false;
                status.Text = "Consultando las versiones…";
                try { status.Text = await Task.Run(() => CompareRelease(selected)); }
                catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
                finally { browse.IsEnabled = compare.IsEnabled = login.IsEnabled = true; }
            };
            buttons.Children.Add(browse);
            buttons.Children.Add(login);
            buttons.Children.Add(compare);
            panel.Children.Add(buttons);
            panel.Children.Add(status);
        }

        public sealed class SettingsEditor : ISettings
        {
            private readonly AureliaPlugin plugin;
            public bool Enabled { get; set; }
            public int PluginUpdateAction { get; set; }
            public bool SilentSteam { get; set; }
            public int Launcher { get; set; }
            public string Library { get; set; }
            public string SelectedExecutable { get; set; }
            internal const string Ask = "Preguntar al instalar";
            internal SettingsEditor(AureliaPlugin plugin) { this.plugin = plugin; BeginEdit(); }
            public void BeginEdit()
            {
                Enabled = plugin.options.AutomaticUpdates;
                PluginUpdateAction = !plugin.options.CheckPluginUpdates ? 0 : plugin.options.InstallPluginOnClick ? 2 : 1;
                SilentSteam = plugin.options.SilentSteam;
                SelectedExecutable = plugin.options.Executable;
                Launcher = plugin.options.LaunchWithAurelia ? 1 : 0;
                Library = plugin.options.DefaultLibrary ?? Ask;
            }
            public void CancelEdit() { BeginEdit(); }
            public bool VerifySettings(out List<string> errors)
            {
                errors = new List<string>();
                if (Enabled && plugin.Manager == null)
                    errors.Add("Activa Unified Download Manager para gestionar las actualizaciones.");
                if ((Enabled || Launcher == 1) && !File.Exists(SelectedExecutable ?? plugin.Executable(false)))
                    errors.Add("Selecciona el ejecutable de Aurelia con el botón Buscar.");
                return errors.Count == 0;
            }
            public void EndEdit()
            {
                plugin.options.Executable = SelectedExecutable;
                plugin.options.LaunchWithAurelia = Launcher == 1;
                plugin.options.DefaultLibrary = Library == Ask ? null : Library;
                plugin.options.AutomaticUpdates = Enabled;
                plugin.options.CheckPluginUpdates = PluginUpdateAction != 0;
                plugin.options.InstallPluginOnClick = PluginUpdateAction == 2;
                plugin.options.SilentSteam = SilentSteam;
                plugin.SavePluginSettings(plugin.options);
            }
        }
    }
}

