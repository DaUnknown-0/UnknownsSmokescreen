// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Anmeldestelle für andere Mods: Renderer (oder ganze Teilbäume), die nur der lokale Spieler wegen seiner Rolle
// sieht, fehlen im öffentlichen Durchgang. Eine Mod meldet sie über PublicFrame.RegisterPrivate an, ohne
// Smokescreen fest zu referenzieren (Reflection auf den Typ "UnknownsSmokescreen.Masking.PublicFrame").
// Zerstörte Einträge räumen sich beim nächsten Durchgang selbst. Nur auf dem Unity-Hauptthread aufrufen.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class PrivateRegistry
{
    private static readonly Dictionary<IntPtr, Renderer> renderers = new();
    private static readonly Dictionary<IntPtr, GameObject> trees = new();
    private static readonly List<IntPtr> dead = new();

    internal static int Count => renderers.Count + trees.Count;

    internal static void Add(Renderer r)
    {
        if (!PassState.Alive(r)) return;
        renderers[r.Pointer] = r;
    }

    internal static void Remove(Renderer r)
    {
        if (!ReferenceEquals(r, null)) renderers.Remove(r.Pointer);
    }

    internal static void Add(GameObject go)
    {
        if (!PassState.Alive(go)) return;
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

    /// <summary>Ist gerade ein gemeldeter Renderer im echten Bild zu sehen? Dann darf auch außerhalb einer Runde
    /// (Lobby, Menü) nicht das fertige Spielbild übernommen werden.</summary>
    internal static bool AnyDrawn()
    {
        if (renderers.Count == 0 && trees.Count == 0) return false;
        foreach (var r in renderers.Values)
            if (PassState.Alive(r) && r.gameObject.activeInHierarchy && PassState.IsDrawn(r)) return true;
        foreach (var go in trees.Values)
            if (PassState.Alive(go) && go.activeInHierarchy) return true;
        return false;
    }
}
