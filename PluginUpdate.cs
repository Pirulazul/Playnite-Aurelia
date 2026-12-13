using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace AureliaSteam
{
    public partial class AureliaPlugin
    {
        private int downloadingPlugin;

        private async void InstallPluginUpdate(ReleaseComparison release)
        {
            if (shutdown.IsCancellationRequested || Interlocked.Exchange(ref downloadingPlugin, 1) != 0) return;
            string package = null;
            try
            {
                var token = shutdown.Token;
                package = await Task.Run(() => DownloadPluginPackage(release, token), token);
                token.ThrowIfCancellationRequested();
                using (Process.Start(InstallerCommand(package))) { }
                // Playnite reads the file asynchronously, so keep it until a later session.
                package = null;
            }
            catch (Exception ex)
            {
                if (!shutdown.IsCancellationRequested)
                {
                    LogManager.GetLogger().Warn(Title + " · " + ex.Message);
                    PlayniteApi.Dialogs.ShowErrorMessage("No se pudo iniciar la actualización del plugin. " +
                        ex.Message + "\nPuedes descargar el paquete desde la notificación de GitHub.", Title);
                    PlayniteApi.Notifications.Add(release.CreateNotification(PluginRepo, null));
                }
            }
            finally
            {
                Interlocked.Exchange(ref downloadingPlugin, 0);
                if (package != null) RemoveTemporaryPackage(package);
            }
        }

        private static ProcessStartInfo InstallerCommand(string package)
        {
            return new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Playnite.DesktopApp.exe"),
                "--installext \"" + package + "\"") { UseShellExecute = false };
        }

        private static void RemoveTemporaryPackage(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string DownloadPluginPackage(ReleaseComparison release, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string version = release.Latest.Label;
            var data = release.Metadata;
            if (release.Installed.CompareTo(release.Latest) >= 0 || !Regex.IsMatch(version, @"^[0-9]+\.[0-9]+\.[0-9]+$") ||
                (string)data["tag_name"] != "v" + version || (bool)data["draft"] || (bool)data["prerelease"])
                throw new InvalidDataException("La versión no es una actualización estable.");

            string name = "AureliaSteam-" + version + ".pext";
            var asset = data["assets"].OfType<JObject>().SingleOrDefault(a => (string)a["name"] == name);
            string url = "https://github.com/" + PluginRepo + "/releases/download/v" + version + "/" + name;
            if (asset == null || (string)asset["browser_download_url"] != url || (string)asset["state"] != "uploaded")
                throw new InvalidDataException("No se encontró el paquete oficial de esta versión.");
            string digest = (string)asset["digest"];
            long size = (long)asset["size"];
            if (size <= 0 || size > 64 * 1024 * 1024 || !Regex.IsMatch(digest ?? "", "^sha256:[0-9a-fA-F]{64}$"))
                throw new InvalidDataException("No se puede verificar el tamaño o el SHA-256 del paquete.");

            string path = Path.Combine(Path.GetTempPath(), "AureliaSteam-" + Guid.NewGuid().ToString("N") + ".pext");
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "AureliaSteam-Playnite";
            request.Timeout = request.ReadWriteTimeout = 30000;
            using (token.Register(request.Abort))
            using (var response = request.GetResponse())
            using (var input = response.GetResponseStream())
            {
                var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                try
                {
                    using (file)
                    {
                        byte[] buffer = new byte[81920];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            if (file.Length + read > size) throw new InvalidDataException("El paquete supera el tamaño anunciado.");
                            file.Write(buffer, 0, read);
                        }
                        VerifyPluginPackage(file, version, size, digest);
                    }
                }
                catch
                {
                    RemoveTemporaryPackage(path);
                    throw;
                }
            }
            return path;
        }

        private static void VerifyPluginPackage(Stream file, string version, long size, string digest)
        {
            file.Position = 0;
            using (var sha = SHA256.Create())
            {
                string hash = "sha256:" + BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (file.Length != size || !hash.Equals(digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("El tamaño o el SHA-256 del paquete no coincide con GitHub.");
            }
            file.Position = 0;
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read, true))
            {
                var manifest = zip.Entries.SingleOrDefault(e => e.FullName == "extension.yaml");
                if (manifest == null || manifest.Length > 65536 || zip.GetEntry("AureliaSteam.dll") == null)
                    throw new InvalidDataException("El paquete del plugin está incompleto.");
                using (var reader = new StreamReader(manifest.Open()))
                {
                    var lines = reader.ReadToEnd().Split('\n').Select(line => line.Trim()).ToArray();
                    if (!lines.Contains("Id: AureliaSteam_" + AureliaId) || !lines.Contains("Version: " + version) ||
                        !lines.Contains("Module: AureliaSteam.dll"))
                        throw new InvalidDataException("El identificador o la versión del plugin no coincide.");
                }
            }
        }
    }
}
