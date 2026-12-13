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
        private readonly LibraryClient steamClient;
        public override LibraryClient Client { get { return steamClient; } }

        private sealed class SteamClient : LibraryClient
        {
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
                path = RequiredExecutable();
                arguments = "play " + game.GameId;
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
            var steamEntries = new HashSet<string>(PlayniteApi.Database.Games.Where(g => g.PluginId == SteamId).Select(g => g.GameId));
            string exe = Executable(false);
            if (exe != null)
            {
                var catalog = JArray.Parse(RunJson(exe, "--json list", null, shutdown.Token, null));
                foreach (var row in catalog.OfType<JObject>())
                {
                    string id = (string)row["app_id"];
                    if (ValidId(id) && !steamEntries.Contains(id))
                        games[id] = Metadata(id, (string)row["name"], null);
                }
            }
            foreach (var library in SteamFolders.Libraries())
            foreach (var manifest in Directory.EnumerateFiles(Path.Combine(library, "steamapps"), "appmanifest_*.acf"))
            {
                string id = Path.GetFileNameWithoutExtension(manifest).Substring("appmanifest_".Length);
                if (!ValidId(id) || steamEntries.Contains(id)) continue;
                string dir = SteamFolders.InstalledDirectory(library, id);
                if (dir != null)
                    games[id] = Metadata(id, SteamFolders.Values(manifest, "name").FirstOrDefault(), dir);
            }
            return games.Values;
        }

        private static GameMetadata Metadata(string id, string name, string directory)
        {
            return new GameMetadata { GameId = id, Name = name ?? id, Source = new MetadataNameProperty("Steam"),
                IsInstalled = directory != null, InstallDirectory = directory };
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
            try
            {
                var db = PlayniteApi.Database;
                int count = db.Games.Count(g => g.PluginId == SteamId);
                if (count == 0) { PlayniteApi.Dialogs.ShowMessage("No hay fichas de la integración de Steam pendientes.", Title); return; }
                if (PlayniteApi.Dialogs.ShowMessage("Se revisarán " + count + " fichas de Steam y se cambiará su integración a Aurelia (Steam). " +
                    "Se conservarán los archivos de los juegos y sus datos en Playnite. Desactiva la importación oficial de Steam para evitar duplicados. ¿Continuar?",
                    Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                int moved;
                using (db.BufferedUpdate()) moved = Migrate(db.Games, game => db.Games.Update(game));
                PlayniteApi.Dialogs.ShowMessage("Fichas migradas: " + moved + ". Pendientes: " + (count - moved) +
                    (count == moved ? "." : " (juegos activos, AppID duplicados o no compatibles)."), Title);
            }
            catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, Title); }
        }
    }
}
