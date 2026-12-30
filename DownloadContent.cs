using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using UnifiedDownloadManagerApiNS.Models;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private sealed class Dlc
        {
            internal string Id, Name;
            internal bool Selected, Installed, Disabled;
            internal ulong? Disk, Download;

            internal static Dlc Parse(JObject row, string parent)
            {
                string id = (string)row["app_id"];
                if (!ValidId(id) || id == parent) throw new InvalidDataException(Loc.Text("InvalidReport"));
                string name = (string)row["name"];
                return new Dlc {
                    Id = id, Name = string.IsNullOrWhiteSpace(name) ? "DLC " + id : name,
                    Selected = true,
                    Installed = (bool?)row["installed"] == true, Disabled = (bool?)row["disabled"] == true,
                    Disk = (ulong?)row["disk_size"], Download = (ulong?)row["download_size"]
                };
            }
        }

        private static IEnumerable<Dlc> LicensedContent(JArray rows, string parent)
        {
            return rows.OfType<JObject>().Where(row => (bool?)row["owned"] == true)
                .Select(row => Dlc.Parse(row, parent)).GroupBy(d => d.Id).Select(g => g.First());
        }

        private sealed class Preview
        {
            internal bool HasDlcReport;
            internal ulong? Size, Download, BaseDisk, BaseDownload;
            internal string[] Languages = new string[0];
            internal string Default, Installed;
            internal List<Dlc> Content = new List<Dlc>();

            internal string Selection()
            {
                if (!HasDlcReport) return null;
                var ids = Content.Where(d => d.Selected).Select(d => d.Id).ToArray();
                return ids.Length == 0 ? "none" : string.Join(",", ids);
            }

            // Some depots publish disk bytes only. Borrow the base game's compression
            // ratio when known, otherwise use disk bytes until fetch_bytes arrives.
            internal ulong? EstimateDlc(Dlc d)
            {
                if (d.Download > 0 || !(d.Disk > 0)) return d.Download;
                if (BaseDownload > 0 && BaseDisk > BaseDownload)
                    return (ulong)Math.Ceiling((decimal)d.Disk.Value * BaseDownload.Value / BaseDisk.Value);
                return d.Disk;
            }

            internal void Recalculate()
            {
                if (!HasDlcReport) return;
                Size = BaseDisk;
                Download = BaseDownload > 0 ? BaseDownload : BaseDisk;
                foreach (var d in Content.Where(d => d.Selected))
                {
                    Size = checked(Size + d.Disk);
                    Download = checked(Download + EstimateDlc(d));
                }
                if (Size == 0) Size = null;
                if (Download == 0) Download = null;
            }
        }

        private static Preview ParsePreview(string json, string id)
        {
            var data = JObject.Parse(json);
            if ((string)data["app_id"] != id) throw new InvalidDataException(Loc.Text("InvalidReport"));
            var result = new Preview {
                Size = (ulong?)data["disk_size"], Download = (ulong?)data["download_size"],
                Default = (string)data["default_language"], Installed = (string)data["installed_language"]
            };
            if (result.Size == 0) result.Size = null;
            if (!(result.Download > 0)) result.Download = result.Size;
            var languages = data["languages"] as JArray;
            if (languages != null)
                result.Languages = languages.Values<string>().Where(ValidLanguage).Distinct().ToArray();
            var game = data["base"] as JObject;
            var rows = data["dlcs"] as JArray;
            if (game != null && rows != null && rows.Count > 0)
            {
                result.HasDlcReport = true;
                result.BaseDisk = (ulong?)game["disk_size"];
                result.BaseDownload = (ulong?)game["download_size"];
                result.Content = LicensedContent(rows, id).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                result.Recalculate();
            }
            return result;
        }

        private static bool ValidSelection(string ids, string parent)
        {
            if (ids == "none") return true;
            var parts = ids.Split(',');
            return parts.All(id => ValidId(id) && id != parent) && parts.Distinct().Count() == parts.Length;
        }

        private static string InstallKey(string id, string language, string selection)
        {
            return InstallPrefix + id + (language == null ? "" : "-" + language)
                + (selection == null ? "" : "+" + selection);
        }

        private static void PopulateContent(StackPanel panel, Preview preview, Action update)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var all = new Button { Content = Loc.Text("AllDlc"), Margin = new Thickness(0, 0, 8, 4) };
            var none = new Button { Content = Loc.Text("BaseOnly"), Margin = new Thickness(0, 0, 8, 4) };
            buttons.Children.Add(all);
            buttons.Children.Add(none);
            panel.Children.Add(buttons);
            var list = new StackPanel();
            panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 142, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var choices = new List<CheckBox>();
            foreach (var d in preview.Content)
            {
                var box = new CheckBox {
                    IsChecked = d.Selected, Tag = d,
                    Content = new TextBlock { Text = d.Name + " · " + InstallDestination.FormatSize(d.Disk),
                        TextWrapping = TextWrapping.Wrap }, ToolTip = "AppID " + d.Id, Margin = new Thickness(3)
                };
                box.Click += (_, __) => {
                    d.Selected = box.IsChecked == true;
                    update();
                };
                list.Children.Add(box);
                choices.Add(box);
            }
            Action<bool> select = value => {
                foreach (var box in choices) { ((Dlc)box.Tag).Selected = value; box.IsChecked = value; }
                update();
            };
            all.Click += (_, __) => select(true);
            none.Click += (_, __) => select(false);
            all.IsEnabled = none.IsEnabled = choices.Count > 0;
        }

        private static List<Dlc> ReadContent(string exe, string id, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                var data = JObject.Parse(RunJson(exe, "--json dlc " + id, null, limit.Token, null));
                var rows = data["dlc"] as JArray;
                if ((string)data["app_id"] != id || rows == null) throw new InvalidDataException(Loc.Text("InvalidReport"));
                return LicensedContent(rows, id)
                    .OrderByDescending(d => d.Installed || d.Disabled)
                    .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
        }

        private void EnsureContentAvailable(Game game)
        {
            if (!Handles(game) || !game.IsInstalled || game.IsRunning || game.IsInstalling || game.IsUninstalling || game.IsLaunching)
                throw new IOException(Loc.Text("GameUnavailable"));
            if (Manager == null) throw new IOException(Loc.Text("NeedManager"));
            var existing = FindDownload(Manager, game.GameId);
            if (existing != null && ActiveTask(existing)) throw new IOException(Loc.Text("TaskConflict"));
        }

        private async void ManageDlc(Game game)
        {
            try
            {
                string exe = RequiredExecutable();
                string id = game.GameId;
                var token = shutdown.Token;
                var rows = await Task.Run(() => ReadContent(exe, id, token));
                if (rows.Count == 0) { PlayniteApi.Dialogs.ShowMessage(Loc.Text("NoDlc"), Title); return; }
                var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowCloseButton = true });
                window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                window.Title = game.Name + " · " + Loc.Text("ManageDlc");
                window.SizeToContent = SizeToContent.Manual;
                window.Width = Math.Min(800, SystemParameters.WorkArea.Width * 0.94);
                window.Height = Math.Min(510, SystemParameters.WorkArea.Height * 0.94);
                var panel = new DockPanel { Margin = new Thickness(16) };
                window.Content = panel;
                var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var cancel = new Button { Content = Loc.Text("Cancel"), IsCancel = true, MinWidth = 100 };
                var apply = new Button { Content = Loc.Text("Install"), IsEnabled = false, Margin = new Thickness(8,0,0,0), MinWidth = 100 };
                actions.Children.Add(cancel);
                actions.Children.Add(apply);
                DockPanel.SetDock(actions, Dock.Bottom);
                panel.Children.Add(actions);
                var message = new TextBlock { Text = Loc.Text("DlcHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,8) };
                message.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                DockPanel.SetDock(message, Dock.Bottom);
                panel.Children.Add(message);
                var search = new TextBox { Margin = new Thickness(0,0,0,8) };
                var label = new Label { Target = search, Content = Loc.Text("FindDlc") };
                DockPanel.SetDock(label, Dock.Top);
                DockPanel.SetDock(search, Dock.Top);
                panel.Children.Add(label);
                panel.Children.Add(search);
                var list = new ListBox();
                ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
                panel.Children.Add(list);
                foreach (var d in rows)
                {
                    string state = d.Disabled ? Loc.Text("DlcDisabled") : d.Installed ? Loc.Text("DlcActive") : "";
                    list.Items.Add(new ListBoxItem { Tag = d, Content = d.Name + (state == "" ? "" : " · " + state),
                        ToolTip = "AppID " + d.Id });
                }
                search.TextChanged += (_, __) => {
                    list.SelectedIndex = -1;
                    list.Items.Filter = item => ((ListBoxItem)item).Content.ToString().IndexOf(search.Text.Trim(),
                        StringComparison.CurrentCultureIgnoreCase) >= 0;
                };
                Dlc selected = null;
                list.SelectionChanged += (_, __) => {
                    var item = list.SelectedItem as ListBoxItem;
                    selected = item == null ? null : (Dlc)item.Tag;
                    apply.IsEnabled = selected != null;
                    apply.Content = Loc.Text(selected == null || !selected.Installed ? "AddDlc" : selected.Disabled ? "EnableDlc" : "DisableDlc");
                };
                apply.Click += (_, __) => window.DialogResult = true;
                if (window.ShowDialog() != true || selected == null) return;
                EnsureContentAvailable(game);
                string path = await Task.Run(() => SingleInstallDirectory(SteamFolders.Libraries(), id));
                if (selected.Installed)
                {
                    EnsureContentAvailable(game);
                    if (SteamClient.IsRunning()) throw new IOException(Loc.Text("CloseSteamDlc"));
                    string command = (selected.Disabled ? "enable " : "disable ") + selected.Id;
                    await Task.Run(() => RunJson(exe, "--json " + command, null, token, null));
                    var after = await Task.Run(() => ReadContent(exe, id, token));
                    if (!after.Any(d => d.Id == selected.Id && d.Disabled != selected.Disabled && (d.Disabled || d.Installed)))
                        throw new IOException(Loc.Text("DlcFailed"));
                    PlayniteApi.Dialogs.ShowMessage(selected.Name + " · " + Loc.Text(selected.Disabled ? "DlcActive" : "DlcDisabled"), Title);
                    return;
                }
                ulong? estimate = null;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(8));
                    try
                    {
                        var preview = await Task.Run(() => LoadPreview(exe, id, limit.Token));
                        var match = preview.Content.FirstOrDefault(d => d.Id == selected.Id);
                        if (match != null) estimate = preview.EstimateDlc(match);
                    }
                    catch (Exception) { token.ThrowIfCancellationRequested(); } // Optional size hint.
                }
                EnsureContentAvailable(game);
                var manager = Manager;
                var previous = FindDownload(manager, id);
                if (previous != null) manager.RemoveTask(previous);
                var job = new UnifiedDownload {
                    gameID = "dlc-" + id + "-" + selected.Id, pluginId = Id.ToString(),
                    name = game.Name + " · " + selected.Name, sourceName = DownloadSource,
                    fullInstallPath = path, downloadSizeBytes = estimate ?? 0,
                    activity = Loc.Text("Queued"), status = UnifiedDownloadStatus.Queued
                };
                await manager.AddTasks(new List<UnifiedDownload> { job }, true);
            }
            catch (OperationCanceledException) { if (!shutdown.IsCancellationRequested) PlayniteApi.Dialogs.ShowErrorMessage(Loc.Text("DlcFailed"), Title); }
            catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.GetBaseException().Message, Title); }
        }
    }
}
