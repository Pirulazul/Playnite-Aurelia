using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;
using UnifiedDownloadManagerApiNS.Models;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private const string LanguagePrefix = "language-";
        private static readonly Dictionary<string, string> SteamLocales = new Dictionary<string, string> {
            {"english","en"}, {"spanish","es-ES"}, {"latam","es-MX"}, {"french","fr"},
            {"german","de"}, {"italian","it"}, {"portuguese","pt-PT"}, {"brazilian","pt-BR"},
            {"schinese","zh-Hans"}, {"tchinese","zh-Hant"}, {"japanese","ja"}, {"koreana","ko"},
            {"russian","ru"}, {"polish","pl"}, {"dutch","nl"}, {"swedish","sv"}, {"danish","da"},
            {"finnish","fi"}, {"norwegian","nb"}, {"czech","cs"}, {"hungarian","hu"}, {"romanian","ro"},
            {"bulgarian","bg"}, {"greek","el"}, {"turkish","tr"}, {"ukrainian","uk"}, {"thai","th"},
            {"vietnamese","vi"}, {"indonesian","id"}, {"arabic","ar"}
        };

        private static string LanguageLabel(string code)
        {
            if (code == "latam") return "Español (Latinoamérica)";
            string name;
            if (!SteamLocales.TryGetValue(code, out name)) return code;
            try
            {
                var culture = CultureInfo.GetCultureInfo(name);
                var label = culture.DisplayName;
                return char.ToUpper(label[0], CultureInfo.CurrentUICulture) + label.Substring(1);
            }
            catch (CultureNotFoundException) { return code; }
        }

        // Depot config is available before the full estimate. The install preview
        // is authoritative because depots may include DLC-only languages.
        private static string[] DepotLanguages(string json, string id)
        {
            var data = JObject.Parse(json);
            var depots = data["depots"] as JArray;
            if ((string)data["app_id"] != id || depots == null || depots.Count == 0)
                return new string[0];

            // Aurelia offers English even when there is no separate English depot.
            var codes = new SortedSet<string>(StringComparer.Ordinal) { "english" };
            foreach (var depot in depots.OfType<JObject>())
            {
                var config = ((string)depot["config"] ?? "").ToLowerInvariant();
                var parts = config.Split(new[] { "lang:" }, StringSplitOptions.None);
                if (parts.Length != 2) continue;
                if (parts[0].StartsWith("os:") &&
                    !parts[0].Substring(3).Split(',').Any(os => os.Trim() == "windows")) continue;
                var code = parts[1].Trim();
                if (ValidLanguage(code)) codes.Add(code);
            }
            return codes.ToArray();
        }

        private static string[] LoadDepotLanguages(string exe, string id, CancellationToken token)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                return DepotLanguages(RunJson(exe, "--json depots " + id, null, limit.Token, null), id);
            }
        }

        private sealed class InstallChoice
        {
            internal string Library, Language;
        }

        private sealed class Preview
        {
            internal ulong? Size;
            internal string[] Languages = new string[0];
            internal string Default, Installed;
        }

        private static bool ValidLanguage(string code)
        {
            return code != null && Regex.IsMatch(code, @"\A[a-z][a-z0-9_]{0,31}\z");
        }

        private static Preview LoadPreview(string exe, string id, CancellationToken token)
        {
            string json = RunJson(exe, "--json install " + id + " --platform windows --dry-run", null, token, null);
            var data = JObject.Parse(json);
            if ((string)data["app_id"] != id) throw new InvalidDataException(Loc.Text("InvalidReport"));
            var result = new Preview();
            ulong bytes;
            if (ulong.TryParse((string)data["disk_size"], out bytes) && bytes > 0) result.Size = bytes;
            var languages = data["languages"] as JArray;
            if (languages != null)
                result.Languages = languages.Values<string>().Where(ValidLanguage).Distinct().ToArray();
            result.Default = (string)data["default_language"];
            result.Installed = (string)data["installed_language"];
            return result;
        }

        // UDM restores gameID after a restart. Old IDs remain valid.
        private static string TransferAppId(string key)
        {
            if (ValidId(key)) return key;
            if (key == null) return null;
            var fields = key.Split('-');
            if (fields.Length < 2 || !ValidId(fields[1])) return null;
            if (fields.Length == 2 && (fields[0] == "install" || fields[0] == "verify")) return fields[1];
            if (fields.Length == 3 && (fields[0] == "install" || fields[0] == "language") && ValidLanguage(fields[2]))
                return fields[1];
            return null;
        }

        private static string TransferCommand(string key, string target)
        {
            var id = TransferAppId(key);
            if (id == null) throw new InvalidDataException(Loc.Text("GameUnavailable"));
            var fields = key.Split('-');
            if (key.StartsWith(LanguagePrefix, StringComparison.Ordinal)) return "set-language " + id + " " + fields[2];
            if (key.StartsWith(VerifyPrefix, StringComparison.Ordinal)) return "verify " + id;
            if (fields.Length == 1) return "update " + id;
            return "install " + id + " --platform windows --library \"" + (target.EndsWith("\\") ? target + "." : target)
                + "\"" + (fields.Length == 3 ? " --language " + fields[2] : "");
        }

        private async void ChangeLanguage(Game game)
        {
            try
            {
                var manager = Manager;
                if (manager == null) throw new InvalidOperationException(Loc.Text("NeedManager"));
                var exe = Executable();
                if (exe == null) return;
                var choice = ChooseDestination(null, exe, game.GameId, game.Name, null, true);
                if (choice == null) return;
                if (!game.IsInstalled || game.IsRunning || game.IsLaunching || game.IsInstalling || game.IsUninstalling)
                    throw new IOException(Loc.Text("GameUnavailable"));
                var existing = FindDownload(manager, game.GameId);
                if (existing != null)
                {
                    if (ActiveTask(existing))
                        throw new IOException(Loc.Text("LanguageBusy"));
                    manager.RemoveTask(existing);
                }
                var job = new UnifiedDownload {
                    gameID = LanguagePrefix + game.GameId + "-" + choice.Language, pluginId = Id.ToString(),
                    name = game.Name + " · " + LanguageLabel(choice.Language), sourceName = DownloadSource,
                    fullInstallPath = game.InstallDirectory, activity = Loc.Text("Queued"), status = UnifiedDownloadStatus.Queued
                };
                await manager.AddTasks(new List<UnifiedDownload> { job }, true);
            }
            catch (Exception ex) { PlayniteApi.Dialogs.ShowErrorMessage(ex.GetBaseException().Message, Title); }
        }
    }
}
