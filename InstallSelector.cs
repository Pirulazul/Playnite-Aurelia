using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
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
            public string Required { get { return Pending ? Loc.Text("Calculating") : FormatSize(RequiredBytes); } }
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
                Label = (named && label.Length > 0 ? label.ToString() : Loc.Text("NoLabel")) + " (" + root.TrimEnd('\\') + ")";
            }

            internal static string FormatSize(ulong? bytes)
            {
                if (!bytes.HasValue) return Loc.Text("Unavailable");
                string[] units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };
                double value = bytes.Value;
                int unit = 0;
                while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
                return value.ToString(unit == 0 ? "N0" : "N2") + " " + units[unit];
            }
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
            string[] headings = { Loc.Text("Drive"), Loc.Text("Directory"), Loc.Text("Required"), Loc.Text("Available") };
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

        private static void PopulateLanguages(ComboBox selector, string[] codes, bool change, string selected)
        {
            var items = new List<KeyValuePair<string,string>>();
            if (!change) items.Add(new KeyValuePair<string,string>("", Loc.Text("DefaultLanguage")));
            foreach (var code in codes)
                items.Add(new KeyValuePair<string,string>(code, LanguageLabel(code)));
            selector.DisplayMemberPath = "Value";
            selector.SelectedValuePath = "Key";
            selector.ItemsSource = items;
            selector.IsEnabled = items.Count > 1;
            selector.SelectedValue = selected ?? (change ? null : "");
        }

        // The five-second grace period and Aurelia's preview run in parallel.
        // Only the original destination can be accepted without explicit input.
        private sealed class InstallCountdown
        {
            private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
            private readonly System.Diagnostics.Stopwatch elapsed = new System.Diagnostics.Stopwatch();
            private readonly TextBlock notice;
            private readonly Action confirm;
            private bool cancelled, ready;

            internal InstallCountdown(Window window, TextBlock notice, Action confirm)
            {
                this.notice = notice;
                this.confirm = confirm;
                notice.Text = Loc.Text("InstallCountdown", 5);
                notice.Visibility = Visibility.Visible;
                timer.Interval = TimeSpan.FromMilliseconds(100);
                timer.Tick += (_, __) => Tick();
                window.ContentRendered += (_, __) => {
                    if (cancelled || elapsed.IsRunning) return;
                    elapsed.Start();
                    timer.Start();
                };
                // Preview events leave the original click/key available to the control.
                window.PreviewMouseDown += (_, __) => Cancel();
                window.PreviewMouseWheel += (_, __) => Cancel();
                window.PreviewKeyDown += (_, __) => Cancel();
                window.PreviewTouchDown += (_, __) => Cancel();
                window.Closed += (_, __) => Cancel();
            }

            internal void Cancel()
            {
                cancelled = true;
                timer.Stop();
                notice.Visibility = Visibility.Collapsed;
            }

            internal void PreviewReady(bool safe)
            {
                if (!safe) Cancel();
                else ready = true;
            }

            private void Tick()
            {
                if (cancelled) return;
                int seconds = 5 - (int)elapsed.Elapsed.TotalSeconds;
                if (seconds > 0)
                {
                    notice.Text = Loc.Text("InstallCountdown", seconds);
                    return;
                }
                if (!ready)
                {
                    notice.Text = Loc.Text("InstallWaiting");
                    return;
                }
                Cancel();
                confirm();
            }
        }

        private InstallChoice ChooseDestination(List<InstallDestination> destinations, string exe, string appId,
            string gameName, string defaultLibrary, bool change)
        {
            var preferred = change ? null : destinations.FirstOrDefault(d =>
                string.Equals(d.Library, defaultLibrary, StringComparison.OrdinalIgnoreCase));
            bool automatic = preferred != null && options.UnattendedInstall;
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowCloseButton = true });
            window.Title = !change ? Loc.Text("SelectSteam", gameName) : gameName + " · " + Loc.Text("GameLanguage");
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.SizeToContent = SizeToContent.Manual;
            window.Width = Math.Min(change ? 560 : 1020, SystemParameters.WorkArea.Width * 0.94);
            window.Height = Math.Min(SystemParameters.WorkArea.Height * 0.94,
                change ? 305 : Math.Min(620, 415 + 36 * destinations.Count) + (automatic ? 40 : 0));
            var panel = new DockPanel { Margin = new Thickness(16), Background = System.Windows.Media.Brushes.Transparent };
            window.Content = panel;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = Loc.Text("Cancel"), IsCancel = true, MinWidth = 100 };
            var install = new Button { Content = Loc.Text(change ? "ApplyLanguage" : "Install"), IsDefault = true,
                IsEnabled = false, MinWidth = 100, Margin = new Thickness(8, 0, 0, 0) };
            buttons.Children.Add(cancel);
            buttons.Children.Add(install);
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            var notice = SettingsText("");
            notice.FontWeight = FontWeights.SemiBold;
            notice.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(notice, Dock.Bottom);
            panel.Children.Add(notice);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10),
                Text = Loc.Text("Calculating") };
            status.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            DockPanel.SetDock(status, Dock.Bottom);
            panel.Children.Add(status);
            var languages = new ComboBox { IsEnabled = false };
            if (!change) PopulateLanguages(languages, new string[0], false, null);
            var label = new Label { Target = languages, Content = Loc.Text("GameLanguage") };
            var languagePanel = new StackPanel();
            languagePanel.Children.Add(label);
            languagePanel.Children.Add(languages);
            DockPanel.SetDock(languagePanel, Dock.Bottom);
            panel.Children.Add(languagePanel);
            var estimate = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) };
            estimate.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var content = new StackPanel();
            if (!change)
            {
                DockPanel.SetDock(estimate, Dock.Bottom);
                panel.Children.Add(estimate);
                DockPanel.SetDock(content, Dock.Bottom);
                panel.Children.Add(content);
            }
            DataGrid grid = null;
            if (!change)
            {
                grid = DestinationTable(destinations);
                var search = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
                var filter = new Label { Content = Loc.Text("Search"), Target = search };
                DockPanel.SetDock(filter, Dock.Top);
                DockPanel.SetDock(search, Dock.Top);
                panel.Children.Add(filter);
                panel.Children.Add(search);
                panel.Children.Add(grid);
                search.TextChanged += (_, __) => {
                    string term = search.Text.Trim();
                    grid.Items.Filter = row => {
                        var item = (InstallDestination)row;
                        return item.Label.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            item.DirectoryName.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
                    };
                    if (grid.SelectedItem == null && grid.Items.Count > 0) grid.SelectedIndex = 0;
                };
                if (preferred != null) { grid.SelectedItem = preferred; grid.ScrollIntoView(preferred); }
                else grid.SelectedIndex = 0;
            }

            Preview preview = null;
            Func<InstallDestination> destination = () => change ? null : grid.SelectedItem as InstallDestination;
            InstallCountdown countdown = null;
            if (automatic)
            {
                countdown = new InstallCountdown(window, notice, () => {
                    if (!shutdown.IsCancellationRequested && window.IsVisible && install.IsEnabled &&
                        destination() == preferred && Directory.Exists(Path.Combine(preferred.Library, "steamapps")))
                        window.DialogResult = true;
                });
            }
            Action refresh = () => {
                if (preview == null) return;
                var item = destination();
                var language = languages.SelectedValue as string;
                bool selectable = preview.Languages.Length > (change ? 1 : 0);
                install.IsEnabled = (change ? selectable && language != preview.Installed :
                    item != null && !item.Insufficient) && language != null;
                string info = !change && selectable && language == null ? Loc.Text("ChooseAnotherLanguage") :
                    !selectable ? Loc.Text("NoLanguages") :
                    change ? Loc.Text("CurrentLanguage", preview.Installed == null ? Loc.Text("Unavailable") : LanguageLabel(preview.Installed)) :
                    Loc.Text("LanguageHelp");
                if (!change)
                    info += Environment.NewLine + (item == null ? Loc.Text("SelectLibrary") :
                        item.Insufficient ? Loc.Text("Insufficient") :
                        !item.RequiredBytes.HasValue || !item.FreeBytes.HasValue ? Loc.Text("UnknownSpace") : Loc.Text("Estimate"));
                status.Text = info;
            };
            if (!change) grid.SelectionChanged += (_, __) => refresh();
            languages.SelectionChanged += (_, __) => refresh();
            install.Click += (_, __) => window.DialogResult = true;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
            {
                window.Loaded += async (_, __) => {
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    var token = timeout.Token;
                    string[] early = new string[0];
                    if (!change)
                    {
                        try { early = await Task.Run(() => LoadDepotLanguages(exe, appId, token)); }
                        catch (Exception) { /* Optional lookup. Fall back to the full preview. */ }
                        if (!window.IsVisible || token.IsCancellationRequested) return;
                        if (early.Length > 0) PopulateLanguages(languages, early, false, null);
                    }
                    try { preview = await Task.Run(() => LoadPreview(exe, appId, token)); }
                    catch (Exception ex)
                    {
                        if (!window.IsVisible) return;
                        if (countdown != null) countdown.Cancel();
                        if (!change && early.Length > 0)
                        {
                            // A failed size estimate must not discard a choice made while waiting.
                            preview = new Preview { Languages = early };
                        }
                        else
                        {
                            status.Text = Loc.Text("LanguageUnavailable") + Environment.NewLine + ex.GetBaseException().Message;
                            if (!change) {
                                install.Content = Loc.Text("InstallDefault");
                                install.IsEnabled = destination() != null;
                                grid.SelectionChanged += (sender, args) => install.IsEnabled = destination() != null;
                            }
                            return;
                        }
                    }
                    if (!window.IsVisible) return;
                    if (!change)
                    {
                        Action totals = () => {
                            preview.Recalculate();
                            foreach (var item in destinations) { item.RequiredBytes = preview.Size; item.Pending = false; }
                            grid.Items.Refresh();
                            bool partial = preview.Content.Any(d => d.Selected && !(d.Download > 0) && d.Disk > 0);
                            estimate.Text = Loc.Text("SizeSummary", InstallDestination.FormatSize(preview.Download),
                                InstallDestination.FormatSize(preview.Size)) + (partial ? " · " + Loc.Text("PartialSize") : "");
                            refresh();
                        };
                        if (preview.Content.Count > 0)
                        {
                            window.Height = Math.Min(SystemParameters.WorkArea.Height * 0.94, window.Height + 210);
                            if (!options.SelectLicensedDlc)
                                foreach (var dlc in preview.Content) dlc.Selected = false;
                            PopulateContent(content, preview, totals);
                        }
                        totals();
                    }
                    if (change)
                    {
                        string current = preview.Languages.Contains(preview.Installed) ? preview.Installed : preview.Default;
                        PopulateLanguages(languages, preview.Languages, true, current);
                    }
                    else if (!early.SequenceEqual(preview.Languages))
                    {
                        var selected = languages.SelectedValue as string;
                        PopulateLanguages(languages, preview.Languages, false,
                            preview.Languages.Length == 0 ? null : selected);
                    }
                    refresh();
                    if (countdown != null)
                        countdown.PreviewReady(destination() == preferred && install.IsEnabled &&
                            preferred.RequiredBytes.HasValue && preferred.FreeBytes.HasValue && !preferred.Insufficient);
                };
                try
                {
                    if (window.ShowDialog() != true) return null;
                    return new InstallChoice {
                        Download = preview == null ? null : preview.Download,
                        Selection = preview == null ? null : preview.Selection(),
                        Library = change ? null : destination().Library,
                        Language = string.IsNullOrEmpty(languages.SelectedValue as string) ? null : (string)languages.SelectedValue
                    };
                }
                finally { if (countdown != null) countdown.Cancel(); timeout.Cancel(); }
            }
        }
    }
}
