// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Alles, was nur für den öffentlichen Durchgang anders sein soll, läuft über diese Klasse. Sie merkt sich den
// vorigen Zustand und stellt ihn in Restore() wieder her. Restore() läuft in einem finally direkt nach dem
// Durchgang, noch im selben Bildende: Spiel-Logik und das nächste echte Bild sehen nie einen geänderten Wert.
//
// Mittel der Wahl ist Renderer.forceRenderingOff (Unity 2019.3+): schaltet nur das Zeichnen ab, ohne
// OnDisable, Culling-Neuaufbau oder Kollisionsänderung. Fehlt der Aufruf in einer Laufzeit, fällt die Klasse
// auf Renderer.enabled zurück (ebenfalls rein visuell für SpriteRenderer, MeshRenderer, LineRenderer).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class PassState
{
    internal static bool Alive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o.m_CachedPtr != IntPtr.Zero;

    private static bool useEnabled;
    private static bool probed;

    private static readonly List<Renderer> hidden = new(256);
    private static readonly HashSet<IntPtr> hiddenSet = new();
    private static readonly List<Renderer> shown = new(64);
    private static readonly List<(Material mat, int id, float value)> floats = new();
    private static readonly List<(Material mat, int id, Color value)> colors = new();
    private static readonly List<(SpriteRenderer r, Color value)> spriteColors = new();
    private static readonly List<(Material mat, int id, Texture value)> textures = new();
    private static readonly List<(SpriteRenderer r, Sprite value)> spriteSwaps = new();
    private static readonly List<(Transform t, Vector3 value)> positions = new();
    private static readonly List<(Transform t, Vector3 value)> scales = new();
    private static readonly List<(TMPro.TMP_Text t, Color value)> textColors = new();
    internal static int HiddenCount => hidden.Count;
    internal static int ShownCount => shown.Count;
    internal static bool Dirty => hidden.Count + shown.Count + floats.Count + colors.Count + spriteColors.Count + textures.Count + spriteSwaps.Count + positions.Count + scales.Count + textColors.Count > 0;

    // Il2CppInterop ruft get_forceRenderingOff über einen Delegate mit bool-Rückgabe auf. Der wird als 4-Byte-BOOL
    // gelesen, die native Funktion liefert aber nur ein Byte: der Getter meldet dann fast immer true (im Spiel
    // gemessen, explore2). Deshalb wird der ICall hier selbst mit Byte-Signatur aufgelöst.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte GetFlag(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetFlag(IntPtr self, byte value);
    private static GetFlag getForceOff;
    private static SetFlag setForceOff;

    internal static void Probe(Renderer any)
    {
        if (probed || !Alive(any)) return;
        probed = true;
        try
        {
            getForceOff = IL2CPP.ResolveICall<GetFlag>("UnityEngine.Renderer::get_forceRenderingOff");
            setForceOff = IL2CPP.ResolveICall<SetFlag>("UnityEngine.Renderer::set_forceRenderingOff");
            if (getForceOff == null || setForceOff == null) throw new MissingMethodException("forceRenderingOff");
            // Gegenprobe: setzen, lesen, zurück. Stimmt das Gelesene nicht, Rückfall auf enabled.
            bool was = ForceOff(any);
            SetForceOff(any, !was);
            bool flipped = ForceOff(any);
            SetForceOff(any, was);
            if (flipped == was || ForceOff(any) != was) throw new InvalidOperationException("Gegenprobe fehlgeschlagen");
        }
        catch (Exception e)
        {
            useEnabled = true;
            MaskLog.Warn("Renderer.forceRenderingOff nicht nutzbar (" + e.Message + "), Rückfall auf Renderer.enabled.");
        }
    }

    internal static bool ForceOff(Renderer r) => getForceOff(r.Pointer) != 0;
    private static void SetForceOff(Renderer r, bool v) => setForceOff(r.Pointer, v ? (byte)1 : (byte)0);

    private static bool Drawn(Renderer r)
    {
        if (!probed) Probe(r);
        return useEnabled ? r.enabled : r.enabled && !ForceOff(r);
    }

    /// <summary>Renderer im öffentlichen Durchgang nicht zeichnen.</summary>
    internal static void Hide(Renderer r)
    {
        if (!Alive(r) || !hiddenSet.Add(r.Pointer)) return;
        if (!probed) Probe(r);
        if (useEnabled) { if (!r.enabled) return; r.enabled = false; }
        else { if (ForceOff(r)) return; SetForceOff(r, true); }
        hidden.Add(r);
    }

    /// <summary>Zwilling (sonst immer aus) im öffentlichen Durchgang zeichnen.</summary>
    internal static void Show(Renderer twin)
    {
        if (!Alive(twin)) return;
        if (!probed) Probe(twin);
        if (useEnabled) twin.enabled = true; else SetForceOff(twin, false);
        shown.Add(twin);
    }

    /// <summary>Grundzustand eines Zwillings außerhalb des Durchgangs.</summary>
    internal static void Park(Renderer twin)
    {
        if (!Alive(twin)) return;
        if (!probed) Probe(twin);
        if (useEnabled) twin.enabled = false; else { twin.enabled = true; SetForceOff(twin, true); }
    }

    internal static bool IsDrawn(Renderer r) => Alive(r) && Drawn(r);

    internal static void Float(Material m, int id, float value)
    {
        if (!Alive(m)) return;
        float old = m.GetFloat(id);
        if (old == value) return;
        floats.Add((m, id, old));
        m.SetFloat(id, value);
    }

    internal static void Color(Material m, int id, Color value)
    {
        if (!Alive(m)) return;
        var old = m.GetColor(id);
        if (old == value) return;
        colors.Add((m, id, old));
        m.SetColor(id, value);
    }

    internal static void SpriteColor(SpriteRenderer r, Color value)
    {
        if (!Alive(r)) return;
        var old = r.color;
        if (old == value) return;
        spriteColors.Add((r, old));
        r.color = value;
    }

    internal static void Sprite(SpriteRenderer r, Sprite value)
    {
        if (!Alive(r)) return;
        var old = r.sprite;
        if (ReferenceEquals(old, value) || Alive(old) && Alive(value) && old.Pointer == value.Pointer) return;
        spriteSwaps.Add((r, old));
        r.sprite = value;
    }

    /// <summary>Lage eines Objekts nur im Durchgang (z. B. Chatblasen nachrücken). Nur für Objekte ohne Physik.</summary>
    internal static void LocalPosition(Transform t, Vector3 value)
    {
        if (!Alive(t)) return;
        positions.Add((t, t.localPosition));
        t.localPosition = value;
    }

    /// <summary>Größe eines Objekts nur im Durchgang (Kasten der Taskliste). Nur für Objekte ohne Physik.</summary>
    internal static void LocalScale(Transform t, Vector3 value)
    {
        if (!Alive(t)) return;
        scales.Add((t, t.localScale));
        t.localScale = value;
    }

    /// <summary>Textfarbe nur im Durchgang; das Mesh wird sofort neu gebaut und beim Zurückstellen wieder.</summary>
    internal static void TextColor(TMPro.TMP_Text t, Color value)
    {
        if (!Alive(t)) return;
        var old = t.color;
        if (old == value) return;
        textColors.Add((t, old));
        t.color = value;
        t.ForceMeshUpdate(false, false);
    }

    internal static void Texture(Material m, int id, Texture value)
    {
        if (!Alive(m)) return;
        var old = m.GetTexture(id);
        textures.Add((m, id, old));
        m.SetTexture(id, value);
    }

    /// <summary>Stellt jeden Wert wieder her. Läuft auch nach einer Ausnahme vollständig durch.</summary>
    internal static int LastHidden, LastShown;

    internal static void Restore()
    {
        LastHidden = hidden.Count;
        LastShown = shown.Count;
        for (int i = 0; i < hidden.Count; i++)
        {
            var r = hidden[i];
            try { if (Alive(r)) { if (useEnabled) r.enabled = true; else SetForceOff(r, false); } } catch { }
        }
        for (int i = 0; i < shown.Count; i++)
        {
            var r = shown[i];
            try { if (Alive(r)) { if (useEnabled) r.enabled = false; else SetForceOff(r, true); } } catch { }
        }
        for (int i = floats.Count - 1; i >= 0; i--) { var x = floats[i]; try { if (Alive(x.mat)) x.mat.SetFloat(x.id, x.value); } catch { } }
        for (int i = colors.Count - 1; i >= 0; i--) { var x = colors[i]; try { if (Alive(x.mat)) x.mat.SetColor(x.id, x.value); } catch { } }
        for (int i = spriteColors.Count - 1; i >= 0; i--) { var x = spriteColors[i]; try { if (Alive(x.r)) x.r.color = x.value; } catch { } }
        for (int i = textures.Count - 1; i >= 0; i--) { var x = textures[i]; try { if (Alive(x.mat)) x.mat.SetTexture(x.id, x.value); } catch { } }
        for (int i = spriteSwaps.Count - 1; i >= 0; i--) { var x = spriteSwaps[i]; try { if (Alive(x.r)) x.r.sprite = x.value; } catch { } }
        for (int i = positions.Count - 1; i >= 0; i--) { var x = positions[i]; try { if (Alive(x.t)) x.t.localPosition = x.value; } catch { } }
        for (int i = scales.Count - 1; i >= 0; i--) { var x = scales[i]; try { if (Alive(x.t)) x.t.localScale = x.value; } catch { } }
        for (int i = textColors.Count - 1; i >= 0; i--) { var x = textColors[i]; try { if (Alive(x.t)) { x.t.color = x.value; x.t.ForceMeshUpdate(false, false); } } catch { } }
        hidden.Clear(); hiddenSet.Clear(); shown.Clear(); floats.Clear(); colors.Clear(); spriteColors.Clear(); textures.Clear(); spriteSwaps.Clear();
        positions.Clear(); scales.Clear(); textColors.Clear();
    }
}

/// <summary>Renderer-Listen von Teilbäumen. Neu eingelesen in jedem Bild, in dem sich die Zahl der Kinder an der
/// Wurzel oder der Aktiv-Zustand geändert hat, sonst spätestens alle 8 Bilder. Ein neues Kind tief im Baum ist
/// damit höchstens 8 Bilder lang ungeschützt; die betroffenen Bäume (Knöpfe, Pfeile) bekommen neue Kinder nur
/// beim Anlegen, und das fällt mit einer Änderung der Kinderzahl zusammen.</summary>
internal static class Trees
{
    private sealed class Entry { public Renderer[] List; public int Frame; public int Children; }
    private static readonly Dictionary<IntPtr, Entry> cache = new();
    private static int frame;

    internal static void NextFrame(int f)
    {
        frame = f;
        if (cache.Count > 4096) cache.Clear();
    }

    internal static void Clear() => cache.Clear();

    internal static Renderer[] Of(GameObject go)
    {
        if (!PassState.Alive(go)) return Array.Empty<Renderer>();
        int children = go.transform.childCount;
        if (!cache.TryGetValue(go.Pointer, out var e) || frame - e.Frame >= 8 || e.Children != children)
        {
            var arr = go.GetComponentsInChildren<Renderer>(true);
            var list = new Renderer[arr.Length];
            for (int i = 0; i < arr.Length; i++) list[i] = arr[i];
            e ??= new Entry();
            e.List = list; e.Frame = frame; e.Children = children;
            cache[go.Pointer] = e;
        }
        return e.List;
    }

    internal static void Hide(GameObject go)
    {
        if (!PassState.Alive(go) || !go.activeInHierarchy) return;
        foreach (var r in Of(go)) PassState.Hide(r);
    }

    internal static void Hide(Component c)
    {
        if (PassState.Alive(c)) Hide(c.gameObject);
    }
}
