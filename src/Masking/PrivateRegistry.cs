// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Anmeldestelle für andere Mods: Renderer (oder ganze Teilbäume), die nur der lokale Spieler wegen seiner Rolle
// sieht, fehlen im öffentlichen Durchgang. Eine Mod meldet sie über PublicFrame.RegisterPrivate an, ohne
// Smokescreen fest zu referenzieren: über die Delegaten im AppDomain (Shared/StreamPrivate.cs, seit 1.1.0) oder per
// Reflection auf den Typ "UnknownsSmokescreen.Masking.PublicFrame".
// Zerstörte Einträge räumen sich beim nächsten Durchgang selbst. Nur auf dem Unity-Hauptthread aufrufen.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class PrivateRegistry
{
    private static readonly Dictionary<IntPtr, Renderer> renderers = new();
    private static readonly Dictionary<IntPtr, GameObject> trees = new();
    private static readonly List<IntPtr> dead = new();

    internal static int Count => renderers.Count + trees.Count;

    // Apply() räumt nur im öffentlichen Durchgang auf. Läuft keiner (Stream-Fenster aus), wüchsen die Listen mit jedem
    // gemeldeten Effekt der Sitzung: deshalb räumen sie sich auch beim Wachsen auf.
    private static int sweepAt = 256;

    private static void Sweep()
    {
        if (Count < sweepAt) return;
        dead.Clear();
        foreach (var kv in renderers) if (!PassState.Alive(kv.Value)) dead.Add(kv.Key);
        foreach (var k in dead) renderers.Remove(k);
        dead.Clear();
        foreach (var kv in trees) if (!PassState.Alive(kv.Value)) dead.Add(kv.Key);
        foreach (var k in dead) trees.Remove(k);
        sweepAt = Math.Max(256, Count * 2);
    }

    internal static void Add(Renderer r)
    {
        if (!PassState.Alive(r)) return;
        Sweep();
        renderers[r.Pointer] = r;
    }

    internal static void Remove(Renderer r)
    {
        if (!ReferenceEquals(r, null)) renderers.Remove(r.Pointer);
    }

    internal static void Add(GameObject go)
    {
        if (!PassState.Alive(go)) return;
        Sweep();
        trees[go.Pointer] = go;
    }

    internal static void Remove(GameObject go)
    {
        if (!ReferenceEquals(go, null)) trees.Remove(go.Pointer);
    }

    /// <summary>Im öffentlichen Durchgang: alle gemeldeten Renderer abschalten, tote Einträge entfernen.</summary>
    internal static void Apply()
    {
        if (renderers.Count > 0)
        {
            dead.Clear();
            foreach (var kv in renderers)
            {
                if (!PassState.Alive(kv.Value)) { dead.Add(kv.Key); continue; }
                PassState.Hide(kv.Value);
            }
            foreach (var k in dead) renderers.Remove(k);
        }
        if (trees.Count > 0)
        {
            dead.Clear();
            foreach (var kv in trees)
            {
                if (!PassState.Alive(kv.Value)) { dead.Add(kv.Key); continue; }
                Trees.Hide(kv.Value);
            }
            foreach (var k in dead) trees.Remove(k);
        }
    }

    private static AccessTools.FieldRef<GameObject> rolePanel;
    private static GameObject lastRolePanel;
    private static bool rolePanelSought;

    /// <summary>Das Fenster des Host-Werkzeugs nennt die erzwungenen Rollen und liegt auch in der Lobby offen. Fassungen, die
    /// es nicht selbst anmelden, meldet diese Methode an, bevor es zum ersten Mal in einem Bild steht.</summary>
    internal static void Watch()
    {
        if (!rolePanelSought)
        {
            rolePanelSought = true;
            var type = ModTypes.Find("ForceImpostorMod.RoleControlUI");
            var field = type == null ? null : AccessTools.Field(type, "panel");
            if (field != null && field.IsStatic && field.FieldType == typeof(GameObject)) rolePanel = AccessTools.StaticFieldRefAccess<GameObject>(field);
            else if (type != null) MaskLog.Warn("Host-Werkzeug: Fenster nicht gefunden.");
        }
        if (rolePanel == null) return;
        var now = rolePanel();
        if (ReferenceEquals(now, lastRolePanel)) return;
        lastRolePanel = now;
        Add(now);
    }

    /// <summary>Ist gerade ein gemeldeter Renderer im echten Bild zu sehen? Dann darf auch außerhalb einer Runde
    /// (Lobby, Menü) nicht das fertige Spielbild übernommen werden.</summary>
    internal static bool AnyDrawn()
    {
        if (renderers.Count == 0 && trees.Count == 0) return false;
        foreach (var r in renderers.Values)
            if (PassState.Alive(r) && r.IsInScene() && PassState.IsDrawn(r)) return true;
        foreach (var go in trees.Values)
            if (PassState.Alive(go) && go.IsInScene())
                foreach (var r in Trees.Of(go)) if (PassState.IsDrawn(r)) return true;
        return false;
    }
}
