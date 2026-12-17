using System;
using System.Diagnostics;
using System.IO;

internal static class AureliaPlay
{
    private static int Main(string[] args)
    {
        uint id;
        if (args.Length != 2 || !File.Exists(args[0]) || !uint.TryParse(args[1], out id)) return 2;
        var info = new ProcessStartInfo(args[0], "play " + id) {
            UseShellExecute = false, CreateNoWindow = true
        };
        info.EnvironmentVariables["AURELIA_NO_DAEMON"] = "1";
        ClientLocale.Apply(info);
        using (var child = Process.Start(info))
        {
            child.WaitForExit();
            return child.ExitCode;
        }
    }
}
