using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private sealed class InstallDestination
        {
            // Query the destination itself to respect mounted volumes and user quotas.
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern bool GetDiskFreeSpaceEx(string path, out ulong available, IntPtr total, IntPtr free);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern bool GetVolumePathName(string path, StringBuilder volume, int length);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern bool GetVolumeInformation(string root, StringBuilder label, int length,
                IntPtr serial, IntPtr maxComponent, IntPtr flags, IntPtr fileSystem, int fileSystemLength);

            public string Label { get; private set; }
            public string DirectoryName { get; private set; }
            public string Required { get { return Pending ? "Calculando…" : FormatSize(RequiredBytes); } }
            public string Available { get { return FormatSize(FreeBytes); } }
            internal string Library;
            internal bool Pending = true;
            internal ulong? RequiredBytes, FreeBytes;
            internal bool Insufficient { get { return RequiredBytes > FreeBytes; } }

            internal InstallDestination(string library)
            {
                Library = library;
                DirectoryName = Path.Combine(library, "steamapps", "common");
                string path = Directory.Exists(DirectoryName) ? DirectoryName : Path.Combine(library, "steamapps");
                ulong available;
                if (GetDiskFreeSpaceEx(path, out available, IntPtr.Zero, IntPtr.Zero)) FreeBytes = available;
                var volume = new StringBuilder(1024);
                string root = GetVolumePathName(path, volume, volume.Capacity) ? volume.ToString() : Path.GetPathRoot(path);
                var label = new StringBuilder(261);
                bool named = GetVolumeInformation(root, label, label.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0);
                Label = (named && label.Length > 0 ? label.ToString() : "Sin etiqueta") + " (" + root.TrimEnd('\\') + ")";
            }

            private static string FormatSize(ulong? bytes)
            {
                if (!bytes.HasValue) return "No disponible";
                string[] units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };
                double value = bytes.Value;
                int unit = 0;
                while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
                return value.ToString(unit == 0 ? "N0" : "N2") + " " + units[unit];
            }
        }

        private static ulong? EstimateDiskSize(string exe, string appId, CancellationToken token)
        {
            try
            {
                string json = RunJson(exe, "--json install " + appId + " --dry-run", null, token, null);
                var data = JObject.Parse(json);
                ulong size;
                if ((string)data["app_id"] == appId && ulong.TryParse((string)data["disk_size"], out size) && size > 0)
                    return size;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { LogManager.GetLogger().Warn(Title + " · No se pudo estimar el espacio. " + ex.Message); }
            return null;
        }

        private static DataGrid DestinationTable(List<InstallDestination> destinations)
        {
            var grid = new DataGrid {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
                CanUserReorderColumns = false, CanUserSortColumns = false,
                SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.None,
                MinRowHeight = 32, ItemsSource = destinations
            };
            string[] headings = { "Etiqueta del disco duro", "Directorio de instalación", "Espacio requerido", "Espacio disponible" };
            string[] fields = { "Label", "DirectoryName", "Required", "Available" };
            for (int i = 0; i < fields.Length; i++)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 4, 6, 4)));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(fields[i])));
                if (i >= 2) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                grid.Columns.Add(new DataGridTextColumn {
                    Header = headings[i], Binding = new Binding(fields[i]) { Mode = BindingMode.OneWay },
                    ElementStyle = style, MinWidth = i == 1 ? 210 : 150,
                    Width = i == 1 ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto
                });
            }
            return grid;
        }

        private string ChooseDestination(List<InstallDestination> destinations, string exe, string appId, string gameName)
        {
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowCloseButton = true });
            window.Title = "Selecciona la biblioteca de Steam · " + gameName;
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.SizeToContent = SizeToContent.Manual;
            window.Width = Math.Min(1020, SystemParameters.WorkArea.Width * 0.94);
            window.Height = Math.Min(520, 265 + 36 * destinations.Count);
            var panel = new DockPanel { Margin = new Thickness(16) };
            window.Content = panel;
            var grid = DestinationTable(destinations);
            var search = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
            var filter = new Label { Content = "_Buscar por etiqueta o directorio", Target = search };
            DockPanel.SetDock(filter, Dock.Top);
            DockPanel.SetDock(search, Dock.Top);
            panel.Children.Add(filter);
            panel.Children.Add(search);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 100 };
            var install = new Button { Content = "Instalar", IsDefault = true, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
            buttons.Children.Add(cancel);
            buttons.Children.Add(install);
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
            DockPanel.SetDock(status, Dock.Bottom);
            panel.Children.Add(status);
            panel.Children.Add(grid);
            Action refresh = () => {
                var item = grid.SelectedItem as InstallDestination;
                install.IsEnabled = item != null && !item.Pending && !item.Insufficient;
                status.Text = item == null ? "Selecciona una biblioteca." :
                    item.Pending ? "Consultando el espacio de instalación con Aurelia…" :
                    item.Insufficient ? "Espacio insuficiente. Selecciona otra biblioteca o libera espacio en el disco." :
                    !item.RequiredBytes.HasValue || !item.FreeBytes.HasValue ? "No se pudo comprobar el espacio. Puedes continuar con la instalación." :
                    "El espacio requerido es una estimación del tamaño en disco.";
            };
            grid.SelectionChanged += (_, __) => refresh();
            search.TextChanged += (_, __) => {
                string term = search.Text.Trim();
                grid.Items.Filter = row => {
                    var item = (InstallDestination)row;
                    return item.Label.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        item.DirectoryName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
                };
                if (grid.SelectedItem == null && grid.Items.Count > 0) grid.SelectedIndex = 0;
                refresh();
            };
            grid.SelectedIndex = 0;
            refresh();
            install.Click += (_, __) => window.DialogResult = true;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
            {
                window.Loaded += async (_, __) => {
                    timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    var token = timeout.Token;
                    ulong? estimate = await Task.Run(() => EstimateDiskSize(exe, appId, token));
                    if (!window.IsVisible) return;
                    foreach (var item in destinations) { item.RequiredBytes = estimate; item.Pending = false; }
                    grid.Items.Refresh();
                    refresh();
                };
                try
                {
                    return window.ShowDialog() == true ? ((InstallDestination)grid.SelectedItem).Library : null;
                }
                finally { timeout.Cancel(); }
            }
        }
    }
}
