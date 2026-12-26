// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Unknown's Halloween: der Geist des Opfers, der den Täter an seinem Tatort erschreckt ("Haunted Killers"). Nur der
// Täter sieht ihn. Neuere Fassungen melden ihn selbst an (Shared/StreamPrivate.cs), ältere nicht. Kein fester Verweis;
// ohne die Mod findet die Suche nichts.
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class HalloweenRules
{
    private const string GhostName = "Hw_HauntGhost";
    private static bool resolved, present;
    private static AccessTools.FieldRef<object> scare;
    private static FieldInfo ghost;

    internal static void Apply()
    {
        if (!resolved)
        {
            resolved = true;
            var t = ModTypes.Find("UnknownsHalloween.HwHauntedKiller");
            present = t != null;
            var f = present ? AccessTools.Field(t, "scare") : null;
            ghost = f != null ? AccessTools.Field(f.FieldType, "Go") : null;
            if (ghost != null) scare = AccessTools.StaticFieldRefAccess<object>(f);
            if (present) SelfCheck.Note("Halloween HwHauntedKiller.scare", scare != null);
        }
        if (!present) return;
        if (scare == null) { Trees.Hide(GameObject.Find(GhostName)); return; }      // anderer Stand der Mod: nach dem Namen
        var now = scare();
        if (now != null && ghost.GetValue(now) is GameObject go) Trees.Hide(go);
    }
}
