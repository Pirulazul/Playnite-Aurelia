using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using UnifiedDownloadManagerApiNS;
using UnifiedDownloadManagerApiNS.Interfaces;
using UnifiedDownloadManagerApiNS.Models;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        public IUnifiedDownloadLogic UnifiedDownloadLogic { get; set; }
        private readonly CancellationTokenSource shutdown = new CancellationTokenSource();

        private CancellationTokenSource scan;
        private bool checking;
        private const string DownloadSource = "Steam";
        private const string InstallPrefix = "install-";
        private const string VerifyPrefix = "verify-";
        private const string LegacyInstallSource = "Steam (Aurelia) · Instalación";

        // UDM persists the task ID across restarts. Keep the operation independent of the display label.
        private static void NormalizeDownload(UnifiedDownload job)
        {
            if (!string.Equals(job.pluginId, AureliaId.ToString(), StringComparison.OrdinalIgnoreCase)) return;
            if (job.sourceName == LegacyInstallSource && ValidId(job.gameID))
                job.gameID = InstallPrefix + job.gameID;
            if (job.sourceName != DownloadSource) job.sourceName = DownloadSource;
        }

        private static UnifiedDownload FindDownload(IUnifiedTaskManager manager, string appId)
        {
            return manager.Downloads.Where(job => job.pluginId == AureliaId.ToString() &&
                TransferAppId(job.gameID) == appId).OrderByDescending(ActiveTask).FirstOrDefault();
        }
        private static bool ActiveTask(UnifiedDownload job)
        {
            return job.status == UnifiedDownloadStatus.Running || job.status == UnifiedDownloadStatus.Queued ||
                job.status == UnifiedDownloadStatus.Paused;
        }

        private static bool PendingVerification(UnifiedDownload job)
        {
            return job.gameID.StartsWith(VerifyPrefix, StringComparison.Ordinal) && ActiveTask(job);
        }
        private static bool ProtectedTask(UnifiedDownload job)
        {
            return PendingVerification(job) || (job.gameID.StartsWith("dlc-", StringComparison.Ordinal) && ActiveTask(job));
        }

        private readonly Dictionary<UnifiedDownload, Installer> installers = new Dictionary<UnifiedDownload, Installer>();

        private async void QueueInstall(Game game, Installer controller)
        {
            UnifiedDownload job = null;
            try
            {
                var manager = Manager;
                if (manager == null) throw new InvalidOperationException(Loc.Text("NeedManager"));
                string exe = Executable();
                if (exe == null) { controller.Finish(null); return; }
                var libraries = await Task.Run(() => SteamFolders.Libraries());
                string target = libraries.FirstOrDefault(lib => string.Equals(lib, options.DefaultLibrary, StringComparison.OrdinalIgnoreCase));
                var destinations = await Task.Run(() => libraries.Select(lib => new InstallDestination(lib)).ToList());
                var choice = ChooseDestination(destinations, exe, game.GameId, game.Name, target, false);
                if (choice == null) { controller.Finish(null); return; }
                target = choice.Library;
                var existing = FindDownload(manager, game.GameId);
                if (existing != null)
                {
                    if (ProtectedTask(existing)) throw new InvalidOperationException(Loc.Text("TaskConflict"));
                    if (existing.status == UnifiedDownloadStatus.Running || existing.status == UnifiedDownloadStatus.Queued)
                    {
                        controller.Finish(null);
                        return;
                    }
                    manager.RemoveTask(existing);
                }
                job = new UnifiedDownload { gameID = InstallKey(game.GameId, choice.Language, choice.Selection),
                    downloadSizeBytes = choice.Download ?? 0,
                    name = game.Name, pluginId = Id.ToString(),
                    sourceName = DownloadSource, fullInstallPath = target,
                    activity = Loc.Text("Queued"), status = UnifiedDownloadStatus.Queued };
                installers.Add(job, controller);
                job.PropertyChanged += InstallStatusChanged;
                await manager.AddTasks(new List<UnifiedDownload> { job }, true);
            }
            catch (Exception ex)
            {
                if (job == null) controller.Finish(null); else FinishInstall(job, null);
                PlayniteApi.Dialogs.ShowErrorMessage(ex.GetBaseException().Message, Title);
            }
        }

        private void InstallStatusChanged(object sender, PropertyChangedEventArgs args)
        {
            var job = (UnifiedDownload)sender;
            if (args.PropertyName == "status" && (job.status == UnifiedDownloadStatus.Canceled ||
                job.status == UnifiedDownloadStatus.Paused || job.status == UnifiedDownloadStatus.Error))
                FinishInstall(job, null);
        }

        private bool FinishInstall(UnifiedDownload job, string directory)
        {
            Installer controller;
            if (!installers.TryGetValue(job, out controller)) return false;
            installers.Remove(job);
            job.PropertyChanged -= InstallStatusChanged;
            controller.Finish(directory);
            return true;
        }
        private IUnifiedTaskManager Manager
        {
            get
            {
                var extension = PlayniteApi.Addons.Plugins.FirstOrDefault(p =>
                    p.Id == UnifiedDownloadManagerSharedProperties.Id) as IUnifiedDownloadManager;
                return extension == null ? null : extension.Manager;
            }
        }

        // Frequencies are evaluated at startup, independently of manual checks.
        internal static bool CheckDue(int frequency, DateTime last, DateTime now)
        {
            if (frequency == 6) return false;
            if (last == DateTime.MinValue || last > now) return true;
            switch (frequency)
            {
                case 1: return (now - last).TotalDays >= 1;
                case 2: return (now - last).TotalDays >= 7;
                case 3: return now >= last.AddMonths(1);
                case 4: return now >= last.AddMonths(3);
                case 5: return now >= last.AddMonths(6);
                default: return true;
            }
        }

        private void RecordCheck(string repository)
        {
            if (shutdown.IsCancellationRequested) return;
            if (repository == ClientRepo) options.LastClientCheckUtc = DateTime.UtcNow;
            else if (repository == PluginRepo) options.LastPluginCheckUtc = DateTime.UtcNow;
            else options.LastGameCheckUtc = DateTime.UtcNow;
            try { SavePluginSettings(options); }
            catch (Exception ex) { LogManager.GetLogger().Warn(Title + " · " + ex.Message); }
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() => {
                var now = DateTime.UtcNow;
                if (options.CheckPluginUpdates && CheckDue(options.PluginFrequency, options.LastPluginCheckUtc, now))
                    CheckRelease(PluginRepo, null, options.InstallPluginOnClick);
                if (CheckDue(options.ClientFrequency, options.LastClientCheckUtc, now)) CheckRelease(ClientRepo);
                var manager = Manager;
                if (manager != null && manager.Downloads != null)
                    foreach (var job in manager.Downloads.ToList()) NormalizeDownload(job);
                if (CheckDue(options.GameFrequency, options.LastGameCheckUtc, now)) CheckUpdates(false);
            }), DispatcherPriority.ApplicationIdle);
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            shutdown.Cancel();
        }

        private async void CheckUpdates(bool manual)
        {
            if (shutdown.IsCancellationRequested) return;
            if (checking)
            {
                if (manual) PlayniteApi.Dialogs.ShowMessage(Loc.Text("AlreadyChecking"), Title);
                return;
            }
            if (!manual && !PlayniteApi.Database.Games.Any(g => Handles(g) && g.IsInstalled)) return;
            checking = true;
            scan = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            try
            {
                var manager = Manager;

                string exe = RequiredExecutable();
                var token = scan.Token;
                string json = await Task.Run(() => RunJson(exe, "--json update", null, token, null));
                token.ThrowIfCancellationRequested();
                var updates = JObject.Parse(json)["updates"] as JArray;
                if (updates == null) throw new InvalidDataException(Loc.Text("BadList"));
                RecordCheck(null);
                var ids = new HashSet<string>(updates.OfType<JObject>().Select(row => (string)row["app_id"]));
                var games = PlayniteApi.Database.Games.Where(game => Handles(game) && game.IsInstalled &&
                    !game.IsRunning && !game.IsUninstalling && ids.Contains(game.GameId)).ToList();
                if (games.Count == 0)
                {
                    if (manual) PlayniteApi.Dialogs.ShowMessage(Loc.Text("NoUpdates"), Title);
                    return;
                }
                if (!options.AutomaticUpdates)
                {
                    string message = Loc.Text("UpdatesFound", games.Count);
                    if (!manual)
                    {
                        PlayniteApi.Notifications.Add(new NotificationMessage("AureliaSteam.Available", message,
                            NotificationType.Info, () => CheckUpdates(true)));
                        return;
                    }
                    if (PlayniteApi.Dialogs.ShowMessage(message + " " + Loc.Text("AddQueue"), Title,
                        System.Windows.MessageBoxButton.YesNo) != System.Windows.MessageBoxResult.Yes) return;
                }
                if (manager == null) throw new InvalidOperationException(Loc.Text("EnableManager"));
                await QueueUpdates(manager, games, true);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!shutdown.IsCancellationRequested)
                    PlayniteApi.Notifications.Add(new NotificationMessage("AureliaSteam.Check",
                        Title + " · " + ex.GetBaseException().Message, NotificationType.Error));
            }
            finally { scan.Dispose(); scan = null; checking = false; }
        }

        private async void ManualVerify(Game game)
        {
            try
            {
                var manager = Manager;
                if (manager == null) throw new InvalidOperationException(Loc.Text("ManageDownloads"));
                if (!CanVerify(game)) throw new InvalidOperationException(Loc.Text("VerifyUnavailable"));
                var existing = FindDownload(manager, game.GameId);
                if (existing != null && ActiveTask(existing)) throw new InvalidOperationException(Loc.Text("TaskConflict"));
                if (Executable() == null) return;
                if (PlayniteApi.Dialogs.ShowMessage(Loc.Text("VerifyPrompt", game.Name), Title,
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes) return;
                if (!CanVerify(game)) throw new InvalidOperationException(Loc.Text("VerifyUnavailable"));
                existing = FindDownload(manager, game.GameId);
                if (existing != null)
                {
                    if (ActiveTask(existing)) throw new InvalidOperationException(Loc.Text("TaskConflict"));
                    manager.RemoveTask(existing);
                }
                var job = new UnifiedDownload {
                    gameID = VerifyPrefix + game.GameId, name = game.Name, pluginId = Id.ToString(),
                    sourceName = DownloadSource, fullInstallPath = game.InstallDirectory,
                    activity = Loc.Text("VerifyQueued"), status = UnifiedDownloadStatus.Queued
                };
                await manager.AddTasks(new List<UnifiedDownload> { job }, true);
            }
            catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.GetBaseException().Message, Title); }
        }

        private static bool CanVerify(Game game)
        {
            return Handles(game) && game.IsInstalled && !game.IsRunning && !game.IsLaunching &&
                !game.IsInstalling && !game.IsUninstalling;
        }

        private static void ConfirmVerification(string result, string appId)
        {
            JObject response;
            try { response = JObject.Parse(result); }
            catch (Newtonsoft.Json.JsonException) { throw new InvalidDataException(Loc.Text("VerifyFailed")); }
            if ((string)response["app_id"] != appId || (string)response["status"] != "verified")
                throw new InvalidDataException(Loc.Text("VerifyFailed"));
        }

        private async void ManualUpdate(Game game)
        {
            try
            {
                var manager = Manager;
                if (manager == null) throw new InvalidOperationException(Loc.Text("ManageDownloads"));
                if (Executable() != null) await QueueUpdates(manager, new[] { game }, false);
            }
            catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.GetBaseException().Message, Title); }
        }

        private Task QueueUpdates(IUnifiedTaskManager manager, IEnumerable<Game> games, bool automatic)
        {
            var jobs = new List<UnifiedDownload>();
            foreach (var group in games.GroupBy(g => g.GameId))
            {
                var game = group.First();
                var existing = FindDownload(manager, game.GameId);
                if (existing != null)
                {
                    if (ProtectedTask(existing))
                    {
                        if (automatic) continue;
                        throw new InvalidOperationException(Loc.Text("TaskConflict"));
                    }
                    if (existing.status == UnifiedDownloadStatus.Running || existing.status == UnifiedDownloadStatus.Queued ||
                        (automatic && existing.status != UnifiedDownloadStatus.Completed)) continue;
                    manager.RemoveTask(existing);
                }
                jobs.Add(new UnifiedDownload { gameID = game.GameId, name = game.Name, pluginId = Id.ToString(),
                    sourceName = DownloadSource, fullInstallPath = game.InstallDirectory,
                    activity = Loc.Text("Update"), status = UnifiedDownloadStatus.Queued });
            }
            return jobs.Count == 0 ? Task.FromResult(0) : manager.AddTasks(jobs, true);
        }

        private string RequiredExecutable()
        {
            var exe = Executable(false);
            if (exe == null) throw new FileNotFoundException(Loc.Text("ChooseFromMenu", Title));
            return exe;
        }

        private sealed class TransferProgress
        {
            private string phase;
            public double Received, WorkBytes, Percent, Speed, Eta;
            public double? DownloadSize;
            public double Estimate;
            public double DisplaySize { get { return DownloadSize ?? (Estimate > 0 ? Estimate : WorkBytes); } }

            public bool Read(string line)
            {
                if (!line.StartsWith("{", StringComparison.Ordinal)) return false;
                JObject data;
                try { data = JObject.Parse(line); }
                catch (Newtonsoft.Json.JsonException) { return false; }
                if ((string)data["event"] != "progress") return false;
                var state = (string)data["state"];
                phase = state;
                double total = (double?)data["total_bytes"] ?? 0;
                if (total > 0) WorkBytes = total;
                Percent = Math.Max(0, Math.Min(100, (double?)data["percent"] ?? 0));
                var fetch = (double?)data["fetch_bytes"];
                if (fetch > 0 || (fetch == 0 && state == "downloading" && Estimate == 0)) DownloadSize = fetch;
                if (state == "downloading" && data["bytes_downloaded"] != null)
                    Received = Math.Max(0, ((double?)data["bytes_downloaded"] ?? 0) - ((double?)data["reused_bytes"] ?? 0));
                Speed = (double?)data["speed_bps"] ?? 0;
                Eta = (double?)data["eta_seconds"] ?? 0;
                return true;
            }

            public string Description(bool verify = false)
            {
                if (phase == "verifying") return Loc.Text("Verifying");
                if (phase == "moving") return Loc.Text("Moving");
                if (phase != "downloading") return Loc.Text(verify ? "Verifying" : "Preparing");
                double received = Received / 1048576;
                if (DownloadSize.HasValue) return Loc.Text("Download", received, DownloadSize.Value / 1048576);
                return DisplaySize > 0 ? Loc.Text("Approximate", received, DisplaySize / 1048576) :
                    Loc.Text("UnknownTotal", received);
            }
        }

        private static string RunTransfer(string exe, string arguments, string appId, double estimate, CancellationToken token, Action<TransferProgress> report)
        {
            var elapsed = Stopwatch.StartNew();
            var state = new TransferProgress { Estimate = estimate };
            bool waitingForProgress = true, waitingForData = true;
            return RunJson(exe, "--json " + arguments, appId, token, line => {
                if (!state.Read(line)) return;
                if (waitingForProgress || (waitingForData && state.Received > 0))
                {
                    LogManager.GetLogger().Info(string.Format("Aurelia AppID {0}: {1}, {2:F1} s desde el inicio del comando.",
                        appId, state.Received > 0 ? "primeros datos recibidos" : "primer evento de progreso", elapsed.Elapsed.TotalSeconds));
                    waitingForProgress = false;
                    if (state.Received > 0) waitingForData = false;
                }
                report(state);
            });
        }

        private const string SteamWarningId = "AureliaSteam.SteamRunning";

        private static bool PauseIfSteamRunning(UnifiedDownload job, INotificationsAPI notifications)
        {
            if (!SteamClient.IsRunning())
            {
                notifications.Remove(SteamWarningId);
                return false;
            }
            job.activity = Loc.Text("SteamOpen");
            job.status = UnifiedDownloadStatus.Paused;
            if (!notifications.Messages.Any(message => message.Id == SteamWarningId))
                notifications.Add(SteamWarningId, Loc.Text("SteamPaused", Title), NotificationType.Info);
            return true;
        }

        private sealed class UpdateLogic : IUnifiedDownloadLogic
        {
            private readonly AureliaPlugin plugin;
            internal UpdateLogic(AureliaPlugin plugin) { this.plugin = plugin; }
            public async Task StartDownload(UnifiedDownload job)
            {
                job.status = UnifiedDownloadStatus.Running;
                try
                {
                    NormalizeDownload(job);
                    bool install = job.gameID.StartsWith(InstallPrefix, StringComparison.Ordinal);
                    bool change = job.gameID.StartsWith(LanguagePrefix, StringComparison.Ordinal);
                    bool verify = job.gameID.StartsWith(VerifyPrefix, StringComparison.Ordinal);
                    string appId = TransferAppId(job.gameID);
                    if (appId == null) throw new IOException(Loc.Text("GameUnavailable"));
                    if (!install && PauseIfSteamRunning(job, plugin.PlayniteApi.Notifications)) return;
                    job.activity = Loc.Text(verify ? "Verifying" : "Preparing");
                    bool dlc = job.gameID.StartsWith("dlc-", StringComparison.Ordinal);
                    string transferId = dlc ? job.gameID.Split('-')[2] : appId;
                    if (!install && !dlc) job.downloadSizeBytes = 0;
                    job.downloadedBytes = job.progress = 0;
                    var game = plugin.PlayniteApi.Database.Games.FirstOrDefault(g => Handles(g) && g.GameId == appId);
                    if (verify && !CanVerify(game)) throw new IOException(Loc.Text("VerifyUnavailable"));
                    if (game == null || game.IsRunning || game.IsUninstalling || (!install && !game.IsInstalled) ||
                        ((change || dlc) && (game.IsInstalling || game.IsLaunching)))
                        throw new IOException(Loc.Text("GameUnavailable"));
                    string exe = plugin.RequiredExecutable();
                    var clock = Stopwatch.StartNew();
                    var dispatcher = plugin.PlayniteApi.MainView.UIDispatcher;
                    using (var linked = CancellationTokenSource.CreateLinkedTokenSource(plugin.shutdown.Token,
                        job.gracefulCts.Token, job.forcefulCts.Token))
                    {
                        string directory = await Task.Run(() => {
                            var libraries = SteamFolders.Libraries();
                            string target = null;
                            if ((verify || dlc) && !string.Equals(SingleInstallDirectory(libraries, appId),
                                job.fullInstallPath, StringComparison.OrdinalIgnoreCase))
                                throw new IOException(Loc.Text("InstallChanged"));
                            if (install)
                            {
                                // Steam may have finished the download in a different library while this task was paused.
                                string installed = libraries.Select(lib => SteamFolders.InstalledDirectory(lib, game.GameId, true)).FirstOrDefault(dir => dir != null);
                                if (installed != null) return installed;
                                target = libraries.FirstOrDefault(lib => string.Equals(lib, job.fullInstallPath, StringComparison.OrdinalIgnoreCase));
                                if (target == null) throw new IOException(Loc.Text("Reconnect"));
                            }
                            if (dlc)
                            {
                                var entry = ReadContent(exe, appId, linked.Token).FirstOrDefault(d => d.Id == transferId);
                                if (entry == null) throw new IOException(Loc.Text("GameUnavailable"));
                                if (entry.Installed && !entry.Disabled) return game.InstallDirectory;
                            }
                            string command = TransferCommand(job.gameID, target);
                            string result = RunTransfer(exe, command, transferId, job.downloadSizeBytes, linked.Token, state => {
                                dispatcher.Invoke(() => {
                                    if (job.status != UnifiedDownloadStatus.Running) return;
                                    job.activity = state.Description(verify);
                                    job.downloadedBytes = state.Received;
                                    job.downloadSizeBytes = state.DisplaySize;
                                    job.progress = state.Percent;
                                    job.downloadSpeedBytes = state.Speed;
                                    job.elapsed = clock.Elapsed;
                                    job.eta = TimeSpan.FromSeconds(state.Eta);
                                });
                            });
                            linked.Token.ThrowIfCancellationRequested();
                            if (dlc)
                            {
                                var done = JObject.Parse(result);
                                if ((string)done["app_id"] != transferId || (string)done["status"] != "installed" || (bool?)done["dlc"] != true)
                                    throw new IOException(Loc.Text("DlcFailed"));
                            }
                            if (verify) ConfirmVerification(result, appId);
                            var check = install ? new[] { job.fullInstallPath }.AsEnumerable() : libraries;
                            string confirmed = check.Select(lib => SteamFolders.InstalledDirectory(lib, game.GameId)).FirstOrDefault(dir => dir != null);
                            if (confirmed == null) throw new IOException(Loc.Text("SteamNotConfirmed"));
                            return confirmed;
                        });
                        linked.Token.ThrowIfCancellationRequested();
                        if (install && !plugin.FinishInstall(job, directory))
                        {
                            // Resumed or restored tasks have no live Playnite install controller.
                            game.InstallDirectory = directory;
                            game.IsInstalled = true;
                            plugin.PlayniteApi.Database.Games.Update(game);
                        }
                    }
                    job.progress = 100;
                    job.activity = Loc.Text(install || dlc ? "Installed" : verify ? "Verified" : change ? "LanguageDone" : "Updated");
                    job.completedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    job.status = UnifiedDownloadStatus.Completed;
                    plugin.PlayniteApi.Notifications.Remove("AureliaSteam.SteamDownload." + job.gameID);
                }
                catch (SteamDownloadingException)
                {
                    if (job.status == UnifiedDownloadStatus.Running)
                    {
                        job.activity = Loc.Text("SteamTakingOver");
                        job.status = UnifiedDownloadStatus.Paused;
                        plugin.PlayniteApi.Notifications.Add("AureliaSteam.SteamDownload." + job.gameID,
                            Loc.Text("SteamTakeoverNotice", job.name), NotificationType.Info);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (job.status == UnifiedDownloadStatus.Running) job.status = UnifiedDownloadStatus.Paused;
                }
                catch (Exception ex) { job.activity = ex.GetBaseException().Message; job.status = UnifiedDownloadStatus.Error; }
                finally { job.downloadSpeedBytes = 0; job.eta = TimeSpan.Zero; }
            }
            public Task OnCancelDownload(UnifiedDownload job) { return Task.FromResult(0); }
            public Task OnRemoveDownloadEntry(UnifiedDownload job)
            {
                plugin.FinishInstall(job, null);
                plugin.PlayniteApi.Notifications.Remove("AureliaSteam.SteamDownload." + job.gameID);
                return Task.FromResult(0);
            }
            public void OpenDownloadPropertiesWindow(UnifiedDownload job)
            {
                plugin.PlayniteApi.Dialogs.ShowMessage(job.name + "\n" + job.activity + "\n" + job.fullInstallPath, Title);
            }
        }

        internal sealed class SteamDownloadingException : IOException
        {
            internal SteamDownloadingException(string message) : base(message) { }
        }

        private sealed class SignInRequiredException : IOException
        {
            internal SignInRequiredException(string message) : base(message) { }
        }

        internal static IOException CommandError(int exitCode, string output)
        {
            string prefix = "Aurelia (" + exitCode + ") ";
            if (exitCode == 91) return new SteamDownloadingException(prefix + output);
            string kind = null, detail = output;
            // Transfers can emit several JSON lines before the final error.
            foreach (var line in (output ?? "").Split('\n').Reverse())
            {
                if (!line.TrimStart().StartsWith("{", StringComparison.Ordinal)) continue;
                JObject error;
                try { error = JObject.Parse(line); }
                catch (Newtonsoft.Json.JsonException) { continue; }
                if (error["error"] == null) continue;
                kind = Convert.ToString(error["type"]);
                detail = Convert.ToString(error["error"]);
                break;
            }
            if (string.IsNullOrEmpty(kind))
            {
                switch (exitCode)
                {
                    case 75: kind = "rate_limited"; break;
                    case 77: kind = "auth_required"; break;
                    case 80: kind = "login_denied"; break;
                    case 81: kind = "login_expired"; break;
                    case 82: kind = "timeout"; break;
                    case 85: kind = "disk_full"; break;
                    case 86: kind = "offline"; break;
                    case 89: kind = "steam_running"; break;
                }
            }
            string key = null;
            switch (kind)
            {
                case "steam_downloading": return new SteamDownloadingException(prefix + detail);
                case "access_denied": key = "Denied"; break;
                case "auth_required": case "login_denied": case "login_expired": key = "SignInAgain"; break;
                case "rate_limited": key = "RateLimit"; break;
                case "offline": case "timeout": case "network_timeout": key = "Connection"; break;
                case "disk_full": key = "Insufficient"; break;
                case "steam_running": key = "SteamOpen"; break;
            }
            if (key == null) return new IOException(prefix + detail);
            string message = Loc.Text(key) + Environment.NewLine + prefix + kind + " · " + detail;
            if (key == "SignInAgain") return new SignInRequiredException(message);
            return new IOException(message);
        }

        // Aurelia runs transfers through a daemon. Stopping only the CLI would leave the transfer active.
        private static string RunJson(string exe, string arguments, string appId, CancellationToken token, Action<string> onErrorLine)
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(exe, arguments) { CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
            ConfigureDaemon(info, appId != null);
            using (var process = Process.Start(info))
            {
                process.StandardInput.Close();
                var output = process.StandardOutput.ReadToEndAsync();
                string lastError = null;
                var errors = Task.Run(() => {
                    string line;
                    while ((line = process.StandardError.ReadLine()) != null)
                    {
                        if (onErrorLine != null) onErrorLine(line);
                        if (!string.IsNullOrWhiteSpace(line)) lastError = line;
                    }
                });
                while (!process.WaitForExit(500))
                {
                    if (!token.IsCancellationRequested) continue;
                    if (appId == null) { try { process.Kill(); } catch (InvalidOperationException) { } }
                    else
                    {
                        // Retry if cancellation arrived before Aurelia registered the operation.
                        try { Execute(exe, "install stop " + appId); } catch (IOException) { }
                    }
                }
                errors.GetAwaiter().GetResult();
                string result = output.GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested();
                // doctor exits 1 after reporting failed network checks in its JSON array.
                if (process.ExitCode == 1 && arguments == "--json doctor" &&
                    result.TrimStart().StartsWith("[", StringComparison.Ordinal)) return result;
                if (process.ExitCode != 0)
                    throw CommandError(process.ExitCode, string.IsNullOrWhiteSpace(result) ? lastError : result.Trim());
                return result;
            }
        }
    }
}


