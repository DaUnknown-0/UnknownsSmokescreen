// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Findet Port und Passwort der WebSocket-Schnittstelle von OBS. Gelesen wird die Einstellungsdatei, die OBS auf
// diesem Rechner selbst führt, und nur auf einen Klick des Spielers. Das Passwort geht ausschließlich an
// 127.0.0.1, wird nirgends gespeichert und steht nie im Log.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace UnknownsSmokescreen.Obs;

internal readonly struct ObsConnection
{
    internal readonly bool Enabled;
    internal readonly int Port;
    internal readonly string Password;
    internal ObsConnection(bool enabled, int port, string password) { Enabled = enabled; Port = port; Password = password; }
}

internal static class ObsConnections
{
    internal const int DefaultPort = 4455;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, int inherit, int pid);
    [DllImport("kernel32.dll")] private static extern int CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref int size);

    /// <summary>Full paths of all running OBS programs (empty string where Windows does not tell the path).</summary>
    internal static List<string> Running()
    {
        var found = new List<string>();
        foreach (var name in new[] { "obs64", "obs32", "obs" })
            foreach (var p in Process.GetProcessesByName(name))
                using (p) found.Add(PathOf(p.Id));
        return found;
    }

    // Process.MainModule geht nicht: das Spiel ist ein 32-Bit-Prozess, OBS ein 64-Bit-Prozess.
    private static string PathOf(int pid)
    {
        IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, 0, pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var b = new StringBuilder(1024);
            int n = b.Capacity;
            return QueryFullProcessImageNameW(h, 0, b, ref n) != 0 ? b.ToString() : "";
        }
        finally { CloseHandle(h); }
    }

    /// <summary>All settings files that belong to an OBS on this computer: portable copies that are running, then the installed one.</summary>
    internal static List<ObsConnection> Read(List<string> running)
    {
        var folders = new List<string>();
        foreach (var exe in running)
        {
            // <OBS>\bin\64bit\obs64.exe, tragbare Einstellungen liegen in <OBS>\config\obs-studio
            var root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(exe)));
            if (!string.IsNullOrEmpty(root)) folders.Add(Path.Combine(root, "config", "obs-studio"));
        }
        string appData = Environment.GetEnvironmentVariable("APPDATA");
        if (string.IsNullOrEmpty(appData)) appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        folders.Add(Path.Combine(appData, "obs-studio"));

        var list = new List<ObsConnection>();
        foreach (var folder in folders)
        {
            try
            {
                if (FromJson(Path.Combine(folder, "plugin_config", "obs-websocket", "config.json"), out var c)
                    || FromIni(Path.Combine(folder, "global.ini"), out c)) list.Add(c);
            }
            catch { } // Datei gesperrt, halb geschrieben oder kein JSON: beim nächsten Versuch wieder
        }
        return list;
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static bool FromJson(string path, out ObsConnection c)
    {
        c = default;
        if (!File.Exists(path)) return false;
        var j = JsonNode.Parse(ReadShared(path));
        bool auth = (bool?)j["auth_required"] ?? true;
        c = new ObsConnection((bool?)j["server_enabled"] ?? false, (int?)j["server_port"] ?? DefaultPort, auth ? (string)j["server_password"] : "");
        return true;
    }

    // OBS 28 bis 30: Abschnitt [OBSWebSocket] in global.ini
    private static bool FromIni(string path, out ObsConnection c)
    {
        c = default;
        if (!File.Exists(path)) return false;
        bool inside = false, any = false, enabled = false, auth = true;
        int port = DefaultPort;
        string password = "";
        foreach (var raw in ReadShared(path).Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal)) { inside = line == "[OBSWebSocket]"; continue; }
            int eq = line.IndexOf('=');
            if (!inside || eq < 1) continue;
            string value = line.Substring(eq + 1);
            any = true;
            switch (line.Substring(0, eq))
            {
                case "ServerEnabled": enabled = value == "true"; break;
                case "ServerPort": if (int.TryParse(value, out int p)) port = p; break;
                case "AuthRequired": auth = value == "true"; break;
                case "ServerPassword": password = value; break;
            }
        }
        c = new ObsConnection(enabled, port, auth ? password : "");
        return any;
    }
}
