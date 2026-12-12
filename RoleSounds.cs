// Unknown's Smokescreen - Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Private Rollentöne. Das Stream-Fenster trägt nur das Bild; den Ton nimmt die Aufnahmesoftware vom Spiel selbst.
// Töne, die nur der Träger einer Rolle hört (Hack, Biss, Schild, Spur ...), würden die Rolle deshalb verraten.
// Solange das Stream-Fenster läuft, spielt das Spiel sie gar nicht erst ab, auch nicht für den Spieler (wie 1.0.0).
// Öffentliche Töne (Bombe, Fehlschlag, Draft, Menüklick) bleiben.
using System;
using System.Collections.Generic;
using HarmonyLib;
using TheOtherRoles;
using UnityEngine;

namespace UnknownsSmokescreen;

internal static class RoleSounds
{
    // Aus den TOR-Aufrufern von SoundEffectsManager.play (Buttons, RPCProcedure, Trap, UsablesPatch).
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase) {
        "engineerRepair", "shifterShift", "morphlingSample", "morphlingMorph", "medicShield", "hackerHack", "trackerTrackPlayer",
        "trackerTrackCorpses", "vampireBite", "garlic", "tricksterPlaceBox", "portalUse",
        "jackalSidekick", "ligherLight", "lighterLight", "eraserErase", "cleanerClean",
        "warlockCurse", "securityGuardPlaceCam", "arsonistDouse", "vultureEat", "mediumAsk",
        "pursuerBlank", "witchSpell", "trapperTrap", "timemasterShield", "deputyHandcuff", "tricksterUseBoxVent"
    };

    /// <summary>Seit dem Start unterdrückte Töne (für das Menü).</summary>
    internal static int Suppressed;

    internal static bool Block(string path)
    {
        if (path == null || !StreamController.Active || !SmokescreenPlugin.MuteRoleSounds.Value) return false;
        string key = path.Replace('\\', '/');
        key = key.Substring(key.LastIndexOf('/') + 1);
        if (key.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)) key = key.Substring(0, key.Length - 4);
        if (!Names.Contains(key)) return false;
        Suppressed++;
        return true;
    }
}

[HarmonyPatch(typeof(SoundEffectsManager), nameof(SoundEffectsManager.play))]
internal static class RoleSoundPlay
{
    static bool Prefix(string path, ref AudioSource __result)
    {
        if (!RoleSounds.Block(path)) return true;
        __result = null;
        return false;
    }
}

[HarmonyPatch(typeof(SoundEffectsManager), nameof(SoundEffectsManager.playAtPosition))]
internal static class RoleSoundPlayAtPosition
{
    static bool Prefix(string path) => !RoleSounds.Block(path);
}
