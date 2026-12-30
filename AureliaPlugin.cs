using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using UnifiedDownloadManagerApiNS.Interfaces;
using UnifiedDownloadManagerApiNS.Models;

namespace AureliaSteam
{
    public class Options
    {
        public Options() { CheckPluginUpdates = true; SelectLicensedDlc = true; }
        public bool SelectLicensedDlc { get; set; }
        public bool CheckPluginUpdates { get; set; }
        public bool InstallPluginOnClick { get; set; }
        public bool SilentSteam { get; set; }
        public bool ImportLicensedGames { get; set; }
        public string Executable { get; set; }
        public int ClientFrequency { get; set; }
        public int PluginFrequency { get; set; }
        public int GameFrequency { get; set; }
        public DateTime LastClientCheckUtc { get; set; }
        public DateTime LastPluginCheckUtc { get; set; }
        public DateTime LastGameCheckUtc { get; set; }
        public bool AutomaticUpdates { get; set; }
        public bool LaunchWithAurelia { get; set; }
        public bool UnattendedInstall { get; set; }
        public string DefaultLibrary { get; set; }
    }

    public partial class AureliaPlugin : LibraryPlugin, IUnifiedDownloadProvider
    {
        private static readonly Guid SteamId = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Guid AureliaId = new Guid("830c8e97-99ec-4cb0-8710-10b61b39b433");
        public override Guid Id { get { return AureliaId; } }
        public override string Name { get { return Title; } }
        private readonly Options options;
        private const string Title = "Aurelia (Steam)";

        public AureliaPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new LibraryPluginProperties { HasSettings = true, CanShutdownClient = true };
            steamClient = new SteamClient(() => api.Database.Games.Any(g =>
                (g.PluginId == AureliaId || g.PluginId == SteamId) && (g.IsRunning || g.IsInstalling || g.IsUninstalling)));
            options = LoadPluginSettings<Options>() ?? new Options();
            settings = new SettingsEditor(this);
            UnifiedDownloadLogic = new UpdateLogic(this);
        }

        private static bool Handles(Game game)
        {
            return game != null && game.PluginId == AureliaId && ValidId(game.GameId);
        }

        private static bool ValidId(string value)
        {
            uint id;
            return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
                id > 0 && id.ToString(CultureInfo.InvariantCulture) == value;
        }

        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            if (Handles(args.Game))
                yield return new Installer(this, args.Game);
        }

        public override IEnumerable<UninstallController> GetUninstallActions(GetUninstallActionsArgs args)
        {
            if (Handles(args.Game) && args.Game.IsInstalled)
                yield return new Uninstaller(this, args.Game);
        }

        private void CheckUninstall(Game game)
        {
            if (!Handles(game) || !game.IsInstalled || game.IsRunning || game.IsLaunching || game.IsInstalling)
                throw new InvalidOperationException(Loc.Text("NotInstalled"));
            var manager = Manager;
            if (manager != null && manager.Downloads.Any(job => job.pluginId == Id.ToString() &&
                TransferAppId(job.gameID) == game.GameId &&
                ActiveTask(job)))
                throw new InvalidOperationException(Loc.Text("DownloadActive"));
            if (SteamClient.IsRunning())
                throw new InvalidOperationException(Loc.Text("ExitSteam"));
        }

        private static string SingleInstallDirectory(IEnumerable<string> libraries, string appId)
        {
            var matches = libraries.Where(lib => File.Exists(Path.Combine(lib, "steamapps", "appmanifest_" + appId + ".acf"))).ToList();
            if (matches.Count > 1)
                throw new IOException(Loc.Text("MultipleCopies"));
            string directory = matches.Count == 1 ? SteamFolders.InstalledDirectory(matches[0], appId) : null;
            if (directory == null)
                throw new IOException(Loc.Text("MissingInstall"));
            return directory;
        }

        private static void RemoveGame(string exe, string appId, string directory, IList<string> libraries)
        {
            if (!ValidId(appId) || !string.Equals(directory, SingleInstallDirectory(libraries, appId), StringComparison.OrdinalIgnoreCase))
                throw new IOException(Loc.Text("InstallChanged"));
            string output = RunJson(exe, "--json uninstall " + appId, null, CancellationToken.None, null);
            var result = JObject.Parse(output);
            if ((string)result["app_id"] != appId || (bool?)result["uninstalled"] != true ||
                libraries.Any(lib => File.Exists(Path.Combine(lib, "steamapps", "appmanifest_" + appId + ".acf"))))
                throw new IOException(Loc.Text("Unconfirmed"));
        }

        private sealed class Uninstaller : UninstallController
        {
            private readonly AureliaPlugin plugin;
            public Uninstaller(AureliaPlugin plugin, Game game) : base(game)
            {
                this.plugin = plugin;
                Name = Loc.Text("UninstallWith", Title);
            }

            public override void Uninstall(UninstallActionArgs args)
            {
                plugin.PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(UninstallAsync));
            }

            private async void UninstallAsync()
            {
                var api = plugin.PlayniteApi;
                bool completed = false;
                try
                {
                    plugin.CheckUninstall(Game);
                    string exe = plugin.Executable();
                    if (exe == null) return;
                    string appId = Game.GameId;
                    var libraries = await Task.Run(() => SteamFolders.Libraries());
                    string directory = SingleInstallDirectory(libraries, appId);
                    string prompt = Loc.Text("ConfirmRemoval", Game.Name, directory);
                    if (api.Dialogs.ShowMessage(prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                        return;
                    plugin.CheckUninstall(Game);
                    await Task.Run(() => RemoveGame(exe, appId, directory, libraries));
                    completed = true;
                    InvokeOnUninstalled(new GameUninstalledEventArgs());
                }
                catch (Exception ex) { api.Dialogs.ShowErrorMessage(ex.GetBaseException().Message, Title); }
                finally
                {
                    if (!completed)
                    {
                        var current = api.Database.Games.Get(Game.Id);
                        if (current != null && current.IsUninstalling)
                        {
                            current.IsUninstalling = false;
                            api.Database.Games.Update(current);
                        }
                        Dispose();
                    }
                }
            }
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            if (args.Games == null || args.Games.Count != 1)
                yield break;
            var game = args.Games[0];
            if (Handles(game) && game.IsInstalled)
            {
                yield return new GameMenuItem { Description = Loc.Text("UpdateWith", Title),
                    Action = _ => ManualUpdate(game) };
                yield return new GameMenuItem { Description = Loc.Text("VerifyWith", Title),
                    Action = _ => ManualVerify(game) };
                yield return new GameMenuItem { Description = Title + " · " + Loc.Text("ManageDlc"),
                    Action = _ => ManageDlc(game) };
                yield return new GameMenuItem { Description = Title + " · " + Loc.Text("ChangeLanguage"),
                    Action = _ => ChangeLanguage(game) };
            }
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = Loc.Text("CheckUpdates"), Icon = "UpdateDbIcon",
                Action = _ => CheckUpdates(true) };
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = Loc.Text("Doctor"),
                Action = _ => ShowDoctor(Executable(false)) };
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = Loc.Text("SelectExe"),
                Action = _ => SelectExecutable() };
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = Loc.Text("Login"),
                Action = _ => {
                    try {
                        var exe = Executable();
                        if (exe != null)
                            StartLogin(exe).Dispose();
                    }
                    catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, Title); }
                } };
        }

        private static Process StartLogin(string executable)
        {
            if (!File.Exists(executable))
                throw new FileNotFoundException(Loc.Text("ChooseExe"));
            var info = new ProcessStartInfo(executable, "login") { UseShellExecute = false };
            ConfigureDaemon(info, false);
            return Process.Start(info);
        }

        private static void ConfigureDaemon(ProcessStartInfo info, bool transfer)
        {
            ClientLocale.Apply(info);
            // Only change the child environment. The daemon inherits its idle timeout
            // when spawned and checks for active work before exiting.
            if (transfer)
            {
                info.EnvironmentVariables.Remove("AURELIA_NO_DAEMON");
                info.EnvironmentVariables["AURELIA_DAEMON_IDLE_TIMEOUT"] = "1";
            }
            else info.EnvironmentVariables["AURELIA_NO_DAEMON"] = "1";
        }

        private string BrowseExecutable()
        {
            return PlayniteApi.Dialogs.SelectFile(Loc.Text("WindowsExe") + "|aurelia_windows_x86_64.exe;aurelia.exe|" + Loc.Text("ExeFiles") + " (*.exe)|*.exe");
        }

        private string SelectExecutable()
        {
            var path = BrowseExecutable();
            if (string.IsNullOrEmpty(path))
                return null;
            options.Executable = path;
            SavePluginSettings(options);
            return path;
        }

        private string Executable(bool prompt = true)
        {
            if (File.Exists(options.Executable))
                return options.Executable;
            var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                .Select(dir => dir.Trim().Trim('"')).Where(Path.IsPathRooted).ToList();
            foreach (string name in new[] { "aurelia_windows_x86_64.exe", "aurelia.exe" })
            foreach (string dir in directories)
            {
                string candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
            return prompt ? SelectExecutable() : null;
        }

        private static void Execute(string exe, string arguments)
        {
            var settings = new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            ConfigureDaemon(settings, true); // install stop must reach the transfer's session
            using (var process = new Process { StartInfo = settings })
            {
                var errors = new Queue<string>();
                process.ErrorDataReceived += (_, e) => {
                    if (!string.IsNullOrWhiteSpace(e.Data)) {
                        if (errors.Count == 6) errors.Dequeue();
                        errors.Enqueue(e.Data);
                    }
                };
                process.Start();
                process.StandardInput.Close();
                process.BeginErrorReadLine();
                process.StandardOutput.BaseStream.CopyTo(Stream.Null);
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new IOException(Loc.Text("ExitCode", process.ExitCode, string.Join("\n", errors)));
            }
        }

        private sealed class Installer : InstallController
        {
            private readonly AureliaPlugin plugin;
            public Installer(AureliaPlugin plugin, Game game) : base(game)
            {
                this.plugin = plugin;
                Name = Loc.Text("InstallWith", Title);
            }

            public override void Install(InstallActionArgs args)
            {
                plugin.PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() => plugin.QueueInstall(Game, this)));
            }

            internal void Finish(string directory)
            {
                if (directory == null)
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                else
                    InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData { InstallDirectory = directory }));
            }
        }
    }
}


