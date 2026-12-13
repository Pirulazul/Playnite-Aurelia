using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private const string ClientRepo = "Drackrath/Aurelia";
        private const string PluginRepo = "Pirulazul/Playnite-Aurelia";

        private async void CheckRelease(string repository, Action<string> report = null, bool installOnClick = false)
        {
            try
            {
                var release = await Task.Run(() => {
                    if (repository == PluginRepo)
                    {
                        string version = typeof(AureliaPlugin).Assembly.GetName().Version.ToString(3);
                        return QueryRelease(PluginRepo, ReleaseNumber.Parse(version, false));
                    }
                    string exe = Executable(false);
                    return exe == null ? null : QueryClientRelease(exe);
                }, shutdown.Token);
                if (shutdown.IsCancellationRequested || release == null) return;
                Action install = null;
                if (repository == PluginRepo && installOnClick)
                    install = () => InstallPluginUpdate(release);
                var notice = release.CreateNotification(repository, install);
                if (notice != null) PlayniteApi.Notifications.Add(notice);
                if (report != null)
                    report(notice != null ? "Nueva versión del plugin disponible (" + release.Latest.Label + "). Pulsa la notificación de Playnite para " +
                        (install == null ? "abrir GitHub." : "descargar e instalar.") :
                        "El plugin está al día. Versión instalada: " + release.Installed.Label + ".");
            }
            catch (Exception ex)
            {
                if (shutdown.IsCancellationRequested) return;
                LogManager.GetLogger().Warn(Title + " · Error al comprobar " + repository + ". " + ex.Message);
                if (report != null) report("No se pudo comprobar la versión del plugin. " + ex.Message);
            }
        }

        private sealed class ReleaseComparison
        {
            internal ReleaseNumber Installed, Latest;
            internal JObject Metadata;

            internal NotificationMessage CreateNotification(string repository, Action install)
            {
                if (Installed.CompareTo(Latest) >= 0) return null;
                bool plugin = repository == PluginRepo;
                string url = "https://github.com/" + repository + (plugin ? "/releases" : "");
                string id = plugin ? "AureliaSteam.PluginUpdate" : "AureliaSteam.ClientUpdate";
                string component = plugin ? "del plugin" : "del ejecutable de Aurelia";
                string text = Title + " · Hay una nueva versión " + component + " (" + Latest.Label +
                    "). Tienes la " + Installed.Label + ".";
                if (plugin && install != null)
                    return new NotificationMessage(id, text + " Pulsa para descargar e instalar.", NotificationType.Info, install);
                text += " Pulsa para abrir GitHub.";
                return new NotificationMessage(id, text, NotificationType.Info, () => {
                    try
                    {
                        using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }
                    }
                    catch (Exception ex)
                    {
                        LogManager.GetLogger().Warn("Error al abrir " + url + ". " + ex.Message);
                    }
                });
            }
        }

        private static string CompareRelease(string exe)
        {
            var release = QueryClientRelease(exe);
            int order = release.Installed.CompareTo(release.Latest);
            string result = order < 0 ? "Hay una actualización disponible." :
                order > 0 ? "La versión instalada es posterior." : "Aurelia está al día.";
            return "Instalada: " + release.Installed.Label + " · GitHub: " + release.Latest.Label + ". " + result;
        }

        private static ReleaseComparison QueryClientRelease(string exe)
        {
            string localText;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                try { localText = RunJson(exe, "--version", null, timeout.Token, null); }
                catch (OperationCanceledException) { throw new IOException("Aurelia no respondió a la consulta de versión."); }
            }
            return QueryRelease(ClientRepo, ReleaseNumber.Parse(localText, true));
        }

        private static ReleaseComparison QueryRelease(string repository, ReleaseNumber installed)
        {
            var request = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + repository + "/releases/latest");
            request.UserAgent = "AureliaSteam-Playnite";
            request.Accept = "application/vnd.github+json";
            request.Timeout = request.ReadWriteTimeout = 15000;
            try
            {
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    var metadata = JObject.Parse(reader.ReadToEnd());
                    var latest = ReleaseNumber.Parse((string)metadata["tag_name"], false);
                    return new ReleaseComparison { Installed = installed, Latest = latest, Metadata = metadata };
                }
            }
            catch (WebException ex)
            {
                using (ex.Response)
                    throw new IOException("Instalada: " + installed.Label + ". No se pudo consultar GitHub. " + ex.Message);
            }
        }

        private sealed class ReleaseNumber : IComparable<ReleaseNumber>
        {
            private Version core;
            private string[] prerelease;
            internal string Label { get; private set; }

            internal static ReleaseNumber Parse(string text, bool cli)
            {
                const string number = @"(?<label>(?<core>\d+\.\d+\.\d+)(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z.-]+)?)";
                string pattern = cli ? @"^(?:aurelia\s+)?v?" + number + @"(?:\s+.*)?$" : "^v?" + number + "$";
                var match = Regex.Match((text ?? "").Trim(), pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Version core;
                if (!match.Success || !Version.TryParse(match.Groups["core"].Value, out core))
                    throw new InvalidDataException(cli ? "No se reconoce la versión del ejecutable." : "No se reconoce la etiqueta de versión de GitHub.");
                return new ReleaseNumber { core = core, Label = match.Groups["label"].Value,
                    prerelease = match.Groups["pre"].Value.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries) };
            }

            public int CompareTo(ReleaseNumber other)
            {
                int order = core.CompareTo(other.core);
                if (order != 0) return order;
                if (prerelease.Length == 0 || other.prerelease.Length == 0)
                    return other.prerelease.Length.CompareTo(prerelease.Length);
                for (int i = 0; i < Math.Min(prerelease.Length, other.prerelease.Length); i++)
                {
                    string left = prerelease[i], right = other.prerelease[i];
                    bool a = Regex.IsMatch(left, "^[0-9]+$"), b = Regex.IsMatch(right, "^[0-9]+$");
                    if (a != b) return a ? -1 : 1;
                    if (a && left.Length != right.Length) return left.Length.CompareTo(right.Length);
                    order = string.CompareOrdinal(left, right);
                    if (order != 0) return order;
                }
                return prerelease.Length.CompareTo(other.prerelease.Length);
            }
        }
    }
}
