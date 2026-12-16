using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AureliaSteam
{
    internal static class SteamFolders
    {
        private static readonly Regex InstallField = new Regex(
            "^\\s*\"(appid|StateFlags|installdir)\"\\s+\"([^\"\\r\\n]*)\"\\s*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Steam writes each scalar VDF key/value pair on a separate line.
        internal static IEnumerable<string> Values(string file, string key)
        {
            var pattern = new Regex("^\\s*\"" + key + "\"\\s+\"([^\"\\r\\n]*)\"\\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return File.ReadLines(file).Select(line => pattern.Match(line))
                .Where(match => match.Success)
                .Select(match => match.Groups[1].Value.Replace(@"\\", @"\"));
        }

        internal static List<string> Libraries()
        {
            var roots = new[] {
                ReadSteamPath(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                ReadSteamPath(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
                ReadSteamPath(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
            };
            string root = roots.FirstOrDefault(dir => !string.IsNullOrEmpty(dir) &&
                Directory.Exists(Path.Combine(dir, "steamapps")));
            if (root == null)
                throw new IOException(Loc.Text("NoLibrary"));
            string file = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            IEnumerable<string> paths = new[] { root };
            if (File.Exists(file))
                paths = paths.Concat(Values(file, "path"));
            return paths.Where(path => Path.IsPathRooted(path) && Directory.Exists(Path.Combine(path, "steamapps")))
                .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string ReadSteamPath(RegistryKey hive, string path, string name)
        {
            try
            {
                using (var key = hive.OpenSubKey(path, false))
                    return key == null ? null : key.GetValue(name) as string;
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal static string InstalledDirectory(string library, string appId, bool requireIdle = false)
        {
            string apps = Path.Combine(library, "steamapps");
            string manifest = Path.Combine(apps, "appmanifest_" + appId + ".acf");
            if (!File.Exists(manifest))
                return null;
            string id = null, folder = null;
            uint flags = 0;
            foreach (var line in File.ReadLines(manifest))
            {
                var match = InstallField.Match(line);
                if (!match.Success) continue;
                string value = match.Groups[2].Value;
                switch (match.Groups[1].Value.ToLowerInvariant())
                {
                    case "appid": id = value; break;
                    case "stateflags":
                        if (!uint.TryParse(value, out flags) || (flags & 4) == 0) return null;
                        break;
                    case "installdir": folder = value; break;
                }
                if (id != null && flags != 0 && folder != null) break;
            }
            if (id != appId || flags == 0 || (requireIdle && flags != 4)) return null;
            if (string.IsNullOrWhiteSpace(folder) || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                folder == "." || folder == "..")
                return null;
            string directory = Path.Combine(apps, "common", folder);
            return Directory.Exists(directory) ? directory : null;
        }
    }
}
