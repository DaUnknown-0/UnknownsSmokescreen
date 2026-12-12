// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Kameramonitore (Skeld, Polus, Airship, Fungle): die Bildschirme im Minispiel zeigen RenderTextures, die eigene
// Kameras des Spiels vorher in diesem Bild gezeichnet haben, also mit echten Namensfarben und Ziel-Umrissen.
// Für den öffentlichen Durchgang zeichnet die Maske diese Kameras mit derselben Maske noch einmal in eigene
// Texturen und hängt die Monitore für die Dauer des Durchgangs um.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class CameraScreens
{
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");
    private sealed class Feed { public Camera Source; public RenderTexture Original; public RenderTexture Copy; }
    private static readonly Dictionary<IntPtr, Feed> feeds = new();       // nach Original-Textur
    private static readonly List<(Material mat, IntPtr tex)> consumers = new();
    private static readonly List<(Renderer rend, IntPtr tex)> consumerRenderers = new();
    private static readonly Dictionary<IntPtr, Camera> sources = new();
    private static int scannedFrame;
    /// <summary>Für Testläufe: Monitore und öffentlich neu gezeichnete Kamerabilder im letzten Durchgang, und wie viele
    /// Monitore mangels Quelle schwarz blieben.</summary>
    internal static int LastConsumers, LastFeeds, LastBlanked;
    private static IntPtr scannedGame;
    private static readonly List<Feed> active = new();
    private static Camera proxy;
    internal static int ActiveFeeds => active.Count;

    /// <summary>Merkt sich für das offene Minispiel, welche Materialien eine Kamera-Textur zeigen.</summary>
    internal static void Collect(Minigame game)
    {
        int frame = MaskRunner.Frame;
        // Neu einlesen beim Öffnen und danach alle 30 Bilder (Minispiele hängen Texturen auch später um).
        if (scannedGame != game.Pointer || frame - scannedFrame >= 30)
        {
            scannedGame = game.Pointer;
            scannedFrame = frame;
            consumers.Clear();
            consumerRenderers.Clear();
            sources.Clear();
            foreach (var r in game.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (!PassState.Alive(m) || !m.HasProperty(MainTex)) continue;
                var tex = m.GetTexture(MainTex);
                var rt = PassState.Alive(tex) ? tex.TryCast<RenderTexture>() : null;
                if (rt == null) continue;
                consumers.Add((m, rt.Pointer));
                consumerRenderers.Add((r, rt.Pointer));
            }
            // Quellkameras, auch abgeschaltete, die das Minispiel selbst per Render() zeichnet
            if (consumers.Count > 0)
                foreach (var c in UnityEngine.Object.FindObjectsOfType<Camera>())
                {
                    if (!PassState.Alive(c)) continue;
                    var target = c.targetTexture;
                    if (!PassState.Alive(target)) continue;
                    foreach (var (_, tex) in consumers) if (tex == target.Pointer) { sources[tex] = c; break; }
                }
        }
        LastConsumers = consumers.Count;
        if (consumers.Count == 0) return;
        active.Clear();
        foreach (var kv in sources)
        {
            var c = kv.Value;
            if (!PassState.Alive(c)) continue;
            var target = c.targetTexture;
            if (!PassState.Alive(target) || target.Pointer != kv.Key) continue;
            if (!feeds.TryGetValue(target.Pointer, out var f) || !PassState.Alive(f.Copy) || f.Copy.width != target.width || f.Copy.height != target.height)
            {
                if (f != null && PassState.Alive(f.Copy)) { f.Copy.Release(); UnityEngine.Object.Destroy(f.Copy); }
                f = new Feed { Original = target, Copy = new RenderTexture(target.descriptor) { name = "SmokescreenPublicMonitor", hideFlags = HideFlags.HideAndDontSave } };
                f.Copy.Create();
                feeds[target.Pointer] = f;
            }
            f.Source = c;
            active.Add(f);
        }
    }

    /// <summary>Nach allen Regeln, vor dem Kamerastapel: Monitore öffentlich neu zeichnen und umhängen.</summary>
    internal static void Render()
    {
        LastFeeds = active.Count;
        LastBlanked = 0;
        // Im Zweifel dicht: ein Monitor, dessen Kamera nicht neu gezeichnet werden kann, bleibt öffentlich leer.
        foreach (var (rend, tex) in consumerRenderers)
        {
            if (!PassState.Alive(rend)) continue;
            bool served = false;
            foreach (var f in active) if (PassState.Alive(f.Original) && f.Original.Pointer == tex) { served = true; break; }
            if (!served) { PassState.Hide(rend); LastBlanked++; }
        }
        if (active.Count == 0) return;
        if (!PassState.Alive(proxy))
        {
            var go = new GameObject("SmokescreenMonitorCamera") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            proxy = go.AddComponent<Camera>();
            proxy.enabled = false;
        }
        foreach (var f in active)
        {
            if (!PassState.Alive(f.Source) || !PassState.Alive(f.Copy)) continue;
            proxy.CopyFrom(f.Source);
            proxy.targetTexture = f.Copy;
            proxy.Render();
            foreach (var (mat, tex) in consumers)
                if (tex == f.Original.Pointer) PassState.Texture(mat, MainTex, f.Copy);
        }
        proxy.targetTexture = null;
        active.Clear();
    }

    internal static void Clear()
    {
        foreach (var f in feeds.Values) if (PassState.Alive(f.Copy)) { f.Copy.Release(); UnityEngine.Object.Destroy(f.Copy); }
        feeds.Clear();
        consumers.Clear();
        consumerRenderers.Clear();
        sources.Clear();
        active.Clear();
        scannedGame = IntPtr.Zero;
    }
}
