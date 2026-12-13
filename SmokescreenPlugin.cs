// Unknown's Smokescreen - Copyright (C) 2026 DaUnknown-0
// Licensed under GPL-3.0-or-later. See LICENSE for details.
// Works on top of The Other Roles (https://github.com/TheOtherRolesAU/TheOtherRoles), GPL-3.0.
//
// Stream-Schutz: Das Spielfenster bleibt unverändert. Die Mod zeichnet zusätzlich eine öffentliche Fassung
// (der Spieler ist dort immer ein gewöhnlicher Crewmate) und bringt sie in ein eigenes Stream-Fenster, das
// OBS statt des Spielfensters aufnimmt. Nur lokal: keine RPCs, kein Host nötig.

using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnknownsSmokescreen.Masking;

namespace UnknownsSmokescreen;

/// <summary>When the stream window runs.</summary>
public enum ActivationMode
{
    /// <summary>Only while the game's own Streamer Mode is on (Settings, Gameplay).</summary>
    StreamerMode,
    /// <summary>Always.</summary>
    Always,
    /// <summary>Never: no stream window, no public view, no cost.</summary>
    Off,
}

[BepInPlugin(Guid, Name, Version)]
[BepInProcess("Among Us.exe")]
[BepInDependency("me.eisbison.theotherroles", BepInDependency.DependencyFlags.HardDependency)]
public class SmokescreenPlugin : BasePlugin
{
    public const string Guid = "com.daunknown.smokescreen";
    public const string Name = "Unknown's Smokescreen";
    public const string Version = "1.0.0.3";

    internal static ManualLogSource Logger;

    public static ConfigEntry<ActivationMode> Activation { get; private set; }
    public static ConfigEntry<bool> StatusOverlay { get; private set; }
    public static ConfigEntry<KeyCode> MenuKey { get; private set; }
    public static ConfigEntry<KeyCode> PauseKey { get; private set; }
    public static ConfigEntry<bool> MuteRoleSounds { get; private set; }

    public override void Load()
    {
        Logger = Log;
        BindConfig();
        RegisterInModManager();

        // Public view first (disabled until the controller switches it on), then the controller that feeds
        // the stream window, then the menu.
        PublicFrame.Install(this);
        PublicFrame.Enabled = false;
        AddComponent<StreamController>();
        AddComponent<SmokescreenGui>();

        var harmony = new Harmony(Guid);
        foreach (var type in new[] { typeof(SmokescreenVersionLine), typeof(OptionsMenuButton), typeof(RoleSoundPlay), typeof(RoleSoundPlayAtPosition) })
        {
            try { harmony.CreateClassProcessor(type).Patch(); }
            catch (Exception e) { Log.LogWarning($"Patch {type.Name} failed: {e.Message}"); }
        }
        Log.LogInfo($"{Name} v{Version} loaded. Activation: {Activation.Value}, menu key {MenuKey.Value}, pause key {PauseKey.Value}.");
    }

    // ---- Config ------------------------------------------------------------------------------------------------

    private void BindConfig()
    {
        // Read before binding: does the file already contain the new key? If not, the values of 1.0.0 decide.
        bool hasActivation = FileHasKey(Config.ConfigFilePath, "General", "Activation");

        // 1.0.0 keys: read once for the migration, then removed from the file. Every other entry of 1.0.0
        // (sections Mask, Overlay, Capture, Viewers, Profiles, Diagnostics) is not bound and has no effect.
        // Audio/NeutralRoleSounds keeps its key, so the choice made in 1.0.0 carries over.
        var oldEnabled = Config.Bind("General", "Enabled", true, "Obsolete (1.0.0).");
        var oldOnlyStreamer = Config.Bind("General", "OnlyInStreamerMode", true, "Obsolete (1.0.0).");

        Activation = Config.Bind("General", "Activation", ActivationMode.StreamerMode,
            "When the stream window runs. StreamerMode: only while the game's Streamer Mode is on (Settings > Gameplay). " +
            "Always: always. Off: never (no stream window, no extra cost).");
        if (!hasActivation)
        {
            var migrated = !oldEnabled.Value ? ActivationMode.Off
                : !oldOnlyStreamer.Value ? ActivationMode.Always
                : ActivationMode.StreamerMode;
            Activation.Value = migrated;
            Log.LogInfo($"Config: Activation set to {migrated} (from Enabled={oldEnabled.Value}, OnlyInStreamerMode={oldOnlyStreamer.Value}).");
        }
        Config.Remove(oldEnabled.Definition);
        Config.Remove(oldOnlyStreamer.Definition);

        MenuKey = Config.Bind("General", "MenuKey", KeyCode.F3, "Opens the Smokescreen settings menu (also reachable through the game's options menu).");
        PauseKey = Config.Bind("General", "PauseKey", KeyCode.F7, "Pauses the stream window: it shows the still image until the key is pressed again.");
        StatusOverlay = Config.Bind("General", "StatusOverlay", true, "Shows a small status line in the game window (never in the stream window).");
        MuteRoleSounds = Config.Bind("Audio", "NeutralRoleSounds", true,
            "While the stream window runs, private ability sounds of The Other Roles (hack, bite, shield, track ...) are not played, " +
            "for you either: the recording software takes the sound from the game itself, so they would give your role away.");
        Config.Save();
    }

    /// <summary>Plain text check of a BepInEx config file: is <paramref name="key"/> set in [<paramref name="section"/>]?</summary>
    internal static bool FileHasKey(string path, string section, string key)
    {
        try
        {
            if (!File.Exists(path)) return false;
            string current = null;
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (line[0] == '[' && line[line.Length - 1] == ']') { current = line.Substring(1, line.Length - 2).Trim(); continue; }
                int eq = line.IndexOf('=');
                if (eq > 0 && string.Equals(current, section, StringComparison.Ordinal)
                    && string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.Ordinal)) return true;
            }
        }
        catch (Exception e) { Logger?.LogWarning("Config check failed: " + e.Message); }
        return false;
    }

    private void RegisterInModManager()
    {
        try
        {
            var modData = new Dictionary<string, object> {
                { "Guid", Guid },
                { "Name", Name },
                { "Version", System.Version.Parse(Version) },
                { "RepositoryOwner", "DaUnknown-0" },
                { "RepositoryName", "UnknownsSmokescreen" },
                { "ButtonColor", new Color(0.62f, 0.66f, 0.72f) },
                { "RuntimeEnabled", true }
            };
            AppDomain.CurrentDomain.SetData($"ModManager.RegisteredMod.{Guid}", modData);
        }
        catch (Exception e)
        {
            Logger.LogWarning($"Mod Manager registration failed: {e.Message}");
        }
    }
}

/// <summary>Version line in the PingTracker corner (shared "Unknown's Collective" block).</summary>
[HarmonyPatch(typeof(PingTracker), nameof(PingTracker.Update))]
internal static class SmokescreenVersionLine
{
    private static readonly string Line = $"<color=#B4BCC8>{SmokescreenPlugin.Name} v{SmokescreenPlugin.Version}</color>";

    [HarmonyPriority(Priority.Low)]
    public static void Postfix(PingTracker __instance)
    {
        if (ReferenceEquals(__instance, null) || ReferenceEquals(__instance.text, null) || __instance.text.m_CachedPtr == IntPtr.Zero) return;
        string text = __instance.text.text;
        if (string.IsNullOrEmpty(text)) return;
        UnknownsCollective.Contribute(SmokescreenPlugin.Guid, Line);
        text = UnknownsCollective.Render(__instance.text, text);
        if (!string.Equals(__instance.text.text, text, StringComparison.Ordinal))
            __instance.text.text = text;
    }
}
