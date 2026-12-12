using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using UnifiedDownloadManagerApiNS.Interfaces;

namespace AureliaSteam
{
    public class Options
    {
        public string Executable { get; set; }
        public bool AutomaticUpdates { get; set; }
        public bool LaunchWithAurelia { get; set; }
        public string DefaultLibrary { get; set; }
    }

    public partial class AureliaPlugin : LibraryPlugin, IUnifiedDownloadProvider
    {
        private static readonly Guid SteamId = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Guid AureliaId = new Guid("830c8e97-99ec-4cb0-8710-10b61b39b433");
        public override Guid Id { get { return AureliaId; } }
        public override string Name { get { return "Steam (Aurelia)"; } }
        private readonly Options options;
        private const string Title = "Aurelia para Steam";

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

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            if (args.Games == null || args.Games.Count != 1)
                yield break;
            var game = args.Games[0];
            if (Handles(game) && game.IsInstalled)
                yield return new GameMenuItem { Description = "Actualizar con Aurelia",
                    Action = _ => ManualUpdate(game) };
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = "Comprobar actualizaciones",
                Action = _ => CheckUpdates(true) };
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = "Seleccionar el ejecutable de Aurelia",
                Action = _ => SelectExecutable() };
            yield return new MainMenuItem { MenuSection = "@" + Title, Description = "Iniciar sesión en Aurelia",
                Action = _ => {
                    try {
                        var exe = Executable();
                        if (exe != null)
                            StartLogin(exe);
                    }
                    catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.Message, Title); }
                } };
        }

        private static void StartLogin(string executable)
        {
            if (!File.Exists(executable))
                throw new FileNotFoundException("Selecciona el ejecutable de Aurelia con el botón Buscar.");
            using (Process.Start(new ProcessStartInfo(executable, "login") { UseShellExecute = true })) { }
        }

        private string BrowseExecutable()
        {
            return PlayniteApi.Dialogs.SelectFile("Aurelia para Windows|aurelia_windows_x86_64.exe;aurelia.exe|Ejecutables (*.exe)|*.exe");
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
                    throw new IOException("Aurelia devolvió el código " + process.ExitCode + ".\n" +
                        string.Join("\n", errors) + "\nComprueba tu sesión en el menú de Aurelia.");
            }
        }

        private sealed class Installer : InstallController
        {
            private readonly AureliaPlugin plugin;
            public Installer(AureliaPlugin plugin, Game game) : base(game)
            {
                this.plugin = plugin;
                Name = "Instalar con Aurelia";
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


