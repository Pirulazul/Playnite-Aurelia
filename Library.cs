using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private static readonly string MenuIconPath = Path.Combine(
            Path.GetDirectoryName(typeof(AureliaPlugin).Assembly.Location), "icon.png");
        public override string LibraryIcon { get { return MenuIconPath; } }

        private readonly LibraryClient steamClient;
        public override LibraryClient Client { get { return steamClient; } }

        private sealed class SteamClient : LibraryClient
        {
            public override string Icon { get { return MenuIconPath; } }
            private readonly Func<bool> busy;
            internal SteamClient(Func<bool> busy) { this.busy = busy; }
            internal static string SteamExe()
            {
                var path = SteamFolders.Libraries().First();
                return Path.Combine(path, "steam.exe");
            }
            public override bool IsInstalled
            {
                get { try { return File.Exists(SteamExe()); } catch (IOException) { return false; } }
            }
            public override void Open() { using (Process.Start(SteamExe())) { } }
            internal static bool IsRunning()
            {
                var processes = Process.GetProcessesByName("steam");
                try { return processes.Length > 0; }
                finally { foreach (var process in processes) process.Dispose(); }
            }

            public override void Shutdown()
            {
                if (busy()) return;
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    if (key != null && Convert.ToInt64(key.GetValue("RunningAppID", 0)) != 0) return;
                if (IsRunning() && IsInstalled)
                    using (Process.Start(SteamExe(), "-shutdown")) { }
            }
        }

        public override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            var game = args.Game;
            if (!Handles(game)) yield break;
            bool aurelia = options.LaunchWithAurelia;
            string path = "steam://rungameid/" + game.GameId;
            string arguments = null;
            if (aurelia)
            {
                // AutomaticPlayController has no per-action environment properties.
                arguments = "\"" + RequiredExecutable() + "\" " + game.GameId;
                path = Path.Combine(Path.GetDirectoryName(typeof(AureliaPlugin).Assembly.Location), "AureliaPlay.exe");
            }
            else if (options.SilentSteam)
            {
                try
                {
                    string steam = SteamClient.SteamExe();
                    if (File.Exists(steam))
                    {
                        path = steam;
                        arguments = "-silent -applaunch " + game.GameId;
                    }
                }
                catch (IOException ex) { LogManager.GetLogger().Warn("Se usará la URI de Steam. " + ex.Message); }
            }
            yield return new AutomaticPlayController(game) {
                Name = aurelia ? "Aurelia" : "Steam",
                Type = arguments == null ? AutomaticPlayActionType.Url : AutomaticPlayActionType.File,
                Path = path, Arguments = arguments,
                TrackingMode = TrackingMode.Directory, TrackingPath = game.InstallDirectory
            };
        }

        public override IEnumerable<GameMetadata> GetGames(LibraryGetGamesArgs args)
        {
            var games = new Dictionary<string, GameMetadata>();
            var records = PlayniteApi.Database.Games.ToList();
            var steamEntries = new HashSet<string>(records.Where(g => g.PluginId == SteamId).Select(g => g.GameId));
            var activity = records.Where(Handles).GroupBy(g => g.GameId)
                .ToDictionary(g => g.Key, g => g.Max(record => record.LastActivity));
            string exe = Executable(false);
            if (exe != null)
            {
                var catalog = JArray.Parse(RunJson(exe, "--json list", null, shutdown.Token, null));
                MergeCatalog(games, catalog, steamEntries, activity, false);
                if (options.ImportLicensedGames)
                {
                    try
                    {
                        // Supplement the ordinary catalog rather than replacing it: retain family-sharing and local entries.
                        var licenses = JArray.Parse(RunJson(exe, "--json list --license --filter Game", null, shutdown.Token, null));
                        MergeCatalog(games, licenses, steamEntries, activity, true);
                        PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                            PlayniteApi.Notifications.Remove("AureliaSteam.LicenseFallback")));
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        LogManager.GetLogger().Warn(Title + " · " + Loc.Text("LicenseFallback") + " " + ex.Message);
                        PlayniteApi.MainView.UIDispatcher.BeginInvoke(new Action(() =>
                            PlayniteApi.Notifications.Add("AureliaSteam.LicenseFallback", Title + " · " +
                                Loc.Text("LicenseFallback"), NotificationType.Info)));
                    }
                }
            }
            foreach (var library in SteamFolders.Libraries())
            foreach (var manifest in Directory.EnumerateFiles(Path.Combine(library, "steamapps"), "appmanifest_*.acf"))
            {
                string id = Path.GetFileNameWithoutExtension(manifest).Substring("appmanifest_".Length);
                if (!ValidId(id) || steamEntries.Contains(id)) continue;
                string dir = SteamFolders.InstalledDirectory(library, id);
                if (dir == null) continue;
                GameMetadata game;
                if (!games.TryGetValue(id, out game))
                {
                    DateTime? last;
                    activity.TryGetValue(id, out last);
                    games[id] = game = Metadata(id, SteamFolders.Values(manifest, "name").FirstOrDefault(), last);
                }
                game.IsInstalled = true;
                game.InstallDirectory = dir;
            }
            return games.Values;
        }

        internal static DateTime? ReadLastPlayed(JToken value)
        {
            uint seconds;
            if (value == null || value.Type != JTokenType.Integer ||
                !uint.TryParse((string)value, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out seconds) || seconds == 0)
                return null;
            return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
        }

        private static DateTime? LatestActivity(DateTime? first, DateTime? second)
        {
            if (!first.HasValue) return second;
            if (!second.HasValue) return first;
            return first.Value.ToUniversalTime() >= second.Value.ToUniversalTime() ? first : second;
        }

        internal static void MergeCatalog(Dictionary<string, GameMetadata> games, JArray catalog,
            HashSet<string> steamEntries, Dictionary<string, DateTime?> activity, bool licensed)
        {
            foreach (var row in catalog.OfType<JObject>())
            {
                string id = (string)row["app_id"];
                if (!ValidId(id) || steamEntries.Contains(id)) continue;
                // The CLI filter uses several labels. Do not import DLC/tools/demos as new game entries.
                if (licensed && !string.Equals((string)row["pics_type"], "Game", StringComparison.OrdinalIgnoreCase))
                    continue;
                DateTime? previous;
                activity.TryGetValue(id, out previous);
                DateTime? last = LatestActivity(previous, ReadLastPlayed(row["last_played"]));
                GameMetadata game;
                if (games.TryGetValue(id, out game))
                    game.LastActivity = LatestActivity(game.LastActivity, last);
                else
                    games[id] = Metadata(id, (string)row["name"], last);
            }
        }

        private static GameMetadata Metadata(string id, string name, DateTime? lastActivity)
        {
            return new GameMetadata { GameId = id, Name = name ?? id, Source = new MetadataNameProperty("Steam"),
                LastActivity = lastActivity };
        }

        internal static int Migrate(IEnumerable<Game> records, Action<Game> save)
        {
            var games = records.ToList();
            var claimed = new HashSet<string>(games.Where(Handles).Select(g => g.GameId));
            int moved = 0;
            foreach (var game in games.Where(g => g.PluginId == SteamId && ValidId(g.GameId)))
            {
                if (game.IsRunning || game.IsInstalling || game.IsUninstalling || !claimed.Add(game.GameId)) continue;
                game.PluginId = AureliaId;
                try { save(game); }
                catch { game.PluginId = SteamId; throw; }
                moved++;
            }
            return moved;
        }

        private void MigrateSteam()
        {
            string caption = Loc.Text("PluginRow");
            try
            {
                var db = PlayniteApi.Database;
                int count = db.Games.Count(g => g.PluginId == SteamId);
                if (count == 0) { PlayniteApi.Dialogs.ShowMessage(Loc.Text("NoEntries"), caption); return; }
                if (PlayniteApi.Dialogs.ShowMessage(Loc.Text("ConfirmMigration", count),
                    caption, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                int moved;
                using (db.BufferedUpdate()) moved = Migrate(db.Games, game => db.Games.Update(game));
                PlayniteApi.Dialogs.ShowMessage(Loc.Text("Migrated", moved, count - moved) +
                    (count == moved ? "" : " " + Loc.Text("Skipped")), caption);
            }
            catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, caption); }
        }
    }
}
