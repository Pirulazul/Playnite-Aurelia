using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private static readonly string[] PublicCheckNames = {
            "CM directory", "Session file", "CM logon", "Store call", "Store app details",
            "Store reviews", "News", "Artwork CDN", "config proxy", "environment",
            "Language", "Country", "System locale", "Daemon", "Runner", "Container"
        };

        private static string SafeDetail(string name, string message)
        {
            // Only copy known public output formats. Error messages can include user data.
            if (message.Length > 180) return "";
            string pattern = null;
            switch (name)
            {
                case "Language": case "Country":
                    pattern = @"[a-zA-Z]{2,20} \((?:default|from the system locale|from `config (?:language|country)`)\)"; break;
                case "System locale": pattern = @"(?:not detected|[a-z]{2,3}(?:_[A-Z]{2})?)"; break;
                case "CM directory": pattern = @"\d+ TCP and \d+ WebSocket servers"; break;
                case "Store call": pattern = @"StoreBrowse\.GetItems answered for app \d+"; break;
                case "Store app details": case "Store reviews": case "News": case "Artwork CDN":
                    pattern = @"(?:store\.steampowered\.com|api\.steampowered\.com|cdn\.akamai\.steamstatic\.com)"; break;
                case "Daemon": pattern = @"not running; AURELIA_NO_DAEMON is set, commands run standalone"; break;
                case "libraries": pattern = @"\d+(?:\.\d+)? GiB free"; break;
                case "config proxy": case "environment": pattern = "none|no proxy variables set"; break;
                case "Runner": case "Container": pattern = "not used on this platform|Linux only"; break;
            }
            return pattern != null && Regex.IsMatch(message, @"\A(?:" + pattern + @")\z") ? message : "";
        }

        private static string DownloadRegion(string exe, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    var config = JObject.Parse(RunJson(exe, "--json config download-region", null, limit.Token, null));
                    var manual = config["download_region"] as JObject;
                    var cell = manual ?? config["automatic_region"] as JObject;
                    if (cell == null) return Loc.Text("RegionUnknown");
                    int id;
                    if (!int.TryParse(Convert.ToString(cell["id"]), out id) || id <= 0) return Loc.Text("RegionUnknown");
                    return Loc.Text(manual == null ? "RegionAuto" : "RegionManual",
                        Convert.ToString(cell["name"] ?? cell["key"]), id);
                }
                catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); }
                catch (IOException) { }
                catch (Newtonsoft.Json.JsonException) { }
                return Loc.Text("RegionUnknown");
            }
        }

        private static string DoctorReport(string version, JArray checks, bool share)
        {
            var text = new StringBuilder();
            text.AppendLine(Loc.Text("PluginRow") + " " + typeof(AureliaPlugin).Assembly.GetName().Version.ToString(3)
                + "   ·   Aurelia " + Version.Parse(version).ToString(3));
            // Unrecognised check names may be library paths.
            var categories = new[] { "steam_servers", "steam_login", "steam_web", "libraries",
                "proxy", "region", "daemon", "steam_wine", "linux_runtime" };
            var outcomes = new[] { "ok", "warn", "fail", "skip" };
            if (checks.Count == 0) throw new InvalidDataException(Loc.Text("InvalidReport"));
            foreach (var token in checks)
            {
                var row = token as JObject;
                if (row == null) throw new InvalidDataException(Loc.Text("InvalidReport"));
                string category = Convert.ToString(row["category"]);
                string result = Convert.ToString(row["result"]);
                if (!outcomes.Contains(result)) throw new InvalidDataException(Loc.Text("InvalidReport"));
                if (!categories.Contains(category)) category = "other";
                long ms;
                string timing = long.TryParse(Convert.ToString(row["latency_ms"]), out ms) && ms >= 0
                    ? "   " + ms + " ms" : "";
                string name = Convert.ToString(row["name"]) ?? "";
                if (share && !PublicCheckNames.Contains(name)) name = category;
                string message = Convert.ToString(row["message"]) ?? "";
                if (share) message = SafeDetail(name, message);
                text.AppendLine();
                text.AppendLine("[" + Loc.Text("Result_" + result) + "]  " + name + timing);
                if (message.Length > 0) text.AppendLine(message);
                if (!share && !string.IsNullOrWhiteSpace((string)row["hint"])) text.AppendLine((string)row["hint"]);
            }
            return text.ToString().TrimEnd();
        }

        private void ShowDoctor(string exe)
        {
            if (!File.Exists(exe)) { PlayniteApi.Dialogs.ShowMessage(Loc.Text("MissingExe"), Loc.Text("PluginRow")); return; }
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowCloseButton = true });
            window.Title = Loc.Text("Doctor");
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.SizeToContent = SizeToContent.Manual;
            window.Width = Math.Min(740, SystemParameters.WorkArea.Width * 0.94);
            window.Height = Math.Min(600, SystemParameters.WorkArea.Height * 0.90);
            var panel = new DockPanel { Margin = new Thickness(16) };
            window.Content = panel;
            var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            var copy = new Button { Content = Loc.Text("CopyReport"), IsEnabled = false };
            var retry = new Button { Content = Loc.Text("RunAgain"), Margin = new Thickness(8, 0, 0, 0) };
            actions.Children.Add(copy);
            actions.Children.Add(retry);
            DockPanel.SetDock(actions, Dock.Bottom);
            panel.Children.Add(actions);
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var full = new CheckBox { Content = Loc.Text("FullReport"), Margin = new Thickness(0, 8, 0, 0) };
            full.SetResourceReference(CheckBox.ForegroundProperty, "TextBrush");
            DockPanel.SetDock(full, Dock.Bottom);
            panel.Children.Add(full);
            DockPanel.SetDock(note, Dock.Bottom);
            panel.Children.Add(note);
            var details = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(10) };
            panel.Children.Add(details);
            string summary = null;
            CancellationTokenSource active = null;
            window.Closed += (_, __) => { if (active != null) active.Cancel(); };
            copy.Click += (_, __) => {
                try {
                    Clipboard.SetText(full.IsChecked == true ? details.Text : summary);
                    full.IsChecked = false;
                    note.Text = Loc.Text("CopiedReport");
                }
                catch (System.Runtime.InteropServices.ExternalException ex) { note.Text = ex.Message; }
            };
            Func<Task> run = async () => {
                if (active != null) return;
                copy.IsEnabled = retry.IsEnabled = false;
                full.IsChecked = false;
                note.Text = "";
                details.Text = Loc.Text("Diagnosing");
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
                {
                    active = cts;
                    cts.CancelAfter(TimeSpan.FromSeconds(60));
                    try
                    {
                        var raw = await Task.Run(() => RunJson(exe, "--version", null, cts.Token, null));
                        var version = ReleaseNumber.Parse(raw, true);
                        if (version.CompareTo(ReleaseNumber.Parse("0.6.2", false)) < 0)
                        {
                            details.Text = Loc.Text("DoctorVersion");
                            return;
                        }
                        var json = await Task.Run(() => RunJson(exe, "--json doctor", null, cts.Token, null));
                        var checks = JArray.Parse(json);
                        var number = version.Label.Split('-', '+')[0];
                        var region = await Task.Run(() => DownloadRegion(exe, cts.Token));
                        details.Text = region + Environment.NewLine + Environment.NewLine + DoctorReport(number, checks, false);
                        details.ScrollToHome();
                        summary = DoctorReport(number, checks, true);
                        note.Text = Loc.Text("CopyScope");
                        copy.IsEnabled = true;
                    }
                    catch (OperationCanceledException) { details.Text = Loc.Text("DoctorTimeout"); }
                    catch (Newtonsoft.Json.JsonException) { details.Text = Loc.Text("InvalidReport"); }
                    catch (Exception ex) { details.Text = ex.GetBaseException().Message; }
                    finally { active = null; retry.IsEnabled = true; }
                }
            };
            retry.Click += async (_, __) => await run();
            window.Loaded += async (_, __) => await run();
            window.ShowDialog();
        }
    }
}
