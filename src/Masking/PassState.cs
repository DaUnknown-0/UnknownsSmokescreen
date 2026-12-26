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
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static unsafe class PassState
{
    internal static bool Alive(UnityEngine.Object o) => Native.Ptr(o) != IntPtr.Zero;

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
    private static readonly List<Renderer> switched = new();
    private static readonly List<(Material mat, string name, bool value)> keywords = new();
    internal static int HiddenCount => hidden.Count;
    internal static bool Dirty => hidden.Count + shown.Count + floats.Count + colors.Count + spriteColors.Count + textures.Count + spriteSwaps.Count + positions.Count + scales.Count + textColors.Count
        + switched.Count + keywords.Count > 0;

    // Il2CppInterop ruft get_forceRenderingOff über einen Delegate mit bool-Rückgabe auf. Der wird als 4-Byte-BOOL
    // gelesen, die native Funktion liefert aber nur ein Byte: der Getter meldet dann fast immer true (im Spiel
    // gemessen, explore2). Deshalb wird der ICall hier selbst mit Byte-Signatur aufgelöst.
    private static delegate* unmanaged[Cdecl]<IntPtr, byte> getForceOff;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte, void> setForceOff;

    internal static void Probe(Renderer any)
    {
        if (probed || !Alive(any)) return;
        probed = true;
        try
        {
            getForceOff = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Native.Icall("Renderer::get_forceRenderingOff");
            setForceOff = (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)Native.Icall("Renderer::set_forceRenderingOff");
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
        return r.IsEnabled() && (useEnabled || !ForceOff(r));
    }

    /// <summary>Renderer im öffentlichen Durchgang nicht zeichnen.</summary>
    internal static void Hide(Renderer r)
    {
        if (!Alive(r) || !hiddenSet.Add(r.Pointer)) return;
        if (!probed) Probe(r);
        if (useEnabled) { if (!r.IsEnabled()) return; r.SetEnabled(false); }
        else { if (ForceOff(r)) return; SetForceOff(r, true); }
        hidden.Add(r);
    }

    /// <summary>Hat eine Regel diesen Renderer im laufenden Durchgang versteckt?</summary>
    internal static bool IsHidden(Renderer r) => !ReferenceEquals(r, null) && hiddenSet.Contains(r.Pointer);

    /// <summary>Eigener Renderer, der außerhalb des Durchgangs ganz abgeschaltet ist (enabled = false), damit ihn auch
    /// Mods nicht finden, die nach sichtbaren Renderern suchen.</summary>
    internal static void SwitchOn(Renderer own)
    {
        if (!Alive(own)) return;
        own.SetEnabled(true);
        switched.Add(own);
    }

    /// <summary>Zwilling (sonst immer aus) im öffentlichen Durchgang zeichnen.</summary>
    internal static void Show(Renderer twin)
    {
        if (!Alive(twin)) return;
        if (!probed) Probe(twin);
        if (useEnabled) twin.SetEnabled(true); else SetForceOff(twin, false);
        shown.Add(twin);
    }

    /// <summary>Grundzustand eines Zwillings außerhalb des Durchgangs.</summary>
    internal static void Park(Renderer twin)
    {
        if (!Alive(twin)) return;
        if (!probed) Probe(twin);
        if (useEnabled) twin.SetEnabled(false); else { twin.SetEnabled(true); SetForceOff(twin, true); }
    }

    internal static bool IsDrawn(Renderer r) => Alive(r) && Drawn(r);

    internal static void Float(Material m, int id, float value)
    {
        if (!Alive(m)) return;
        float old = m.Num(id);
        if (old == value) return;
        floats.Add((m, id, old));
        m.SetNum(id, value);
    }

    /// <summary>Schalter eines Shaders (Keyword) nur im Durchgang.</summary>
    internal static void Keyword(Material m, string name, bool on)
    {
        if (!Alive(m)) return;
        bool old = m.IsKeywordEnabled(name);
        if (old == on) return;
        keywords.Add((m, name, old));
        SetKeyword(m, name, on);
    }

    private static void SetKeyword(Material m, string name, bool on) { if (on) m.EnableKeyword(name); else m.DisableKeyword(name); }

    internal static void Color(Material m, int id, Color value)
    {
        if (!Alive(m)) return;
        var old = m.Col(id);
        if (old == value) return;
        colors.Add((m, id, old));
        m.SetCol(id, value);
    }

    internal static void SpriteColor(SpriteRenderer r, Color value)
    {
        if (!Alive(r)) return;
        var old = r.Tint();
        if (old == value) return;
        spriteColors.Add((r, old));
        r.SetTint(value);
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
        positions.Add((t, t.LocalPos()));
        t.SetLocalPos(value);
    }

    /// <summary>Größe eines Objekts nur im Durchgang (Kasten der Taskliste). Nur für Objekte ohne Physik.</summary>
    internal static void LocalScale(Transform t, Vector3 value)
    {
        if (!Alive(t)) return;
        scales.Add((t, t.Scale()));
        t.SetScale(value);
    }

    /// <summary>Textfarbe nur im Durchgang; das Mesh wird sofort neu gebaut und beim Zurückstellen wieder.</summary>
    internal static void TextColor(TMPro.TMP_Text t, Color value)
    {
        if (!Alive(t)) return;
        var old = Texts.ColorOf(t);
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
            try { if (Alive(r)) { if (useEnabled) r.SetEnabled(true); else SetForceOff(r, false); } } catch { }
        }
        for (int i = 0; i < shown.Count; i++)
        {
            var r = shown[i];
            try { if (Alive(r)) { if (useEnabled) r.SetEnabled(false); else SetForceOff(r, true); } } catch { }
        }
        for (int i = 0; i < switched.Count; i++) { var r = switched[i]; try { if (Alive(r)) r.SetEnabled(false); } catch { } }
        for (int i = keywords.Count - 1; i >= 0; i--) { var x = keywords[i]; try { if (Alive(x.mat)) SetKeyword(x.mat, x.name, x.value); } catch { } }
        for (int i = floats.Count - 1; i >= 0; i--) { var x = floats[i]; try { if (Alive(x.mat)) x.mat.SetNum(x.id, x.value); } catch { } }
        for (int i = colors.Count - 1; i >= 0; i--) { var x = colors[i]; try { if (Alive(x.mat)) x.mat.SetCol(x.id, x.value); } catch { } }
        for (int i = spriteColors.Count - 1; i >= 0; i--) { var x = spriteColors[i]; try { if (Alive(x.r)) x.r.SetTint(x.value); } catch { } }
        for (int i = textures.Count - 1; i >= 0; i--) { var x = textures[i]; try { if (Alive(x.mat)) x.mat.SetTexture(x.id, x.value); } catch { } }
        for (int i = spriteSwaps.Count - 1; i >= 0; i--) { var x = spriteSwaps[i]; try { if (Alive(x.r)) x.r.sprite = x.value; } catch { } }
        for (int i = positions.Count - 1; i >= 0; i--) { var x = positions[i]; try { if (Alive(x.t)) x.t.SetLocalPos(x.value); } catch { } }
        for (int i = scales.Count - 1; i >= 0; i--) { var x = scales[i]; try { if (Alive(x.t)) x.t.SetScale(x.value); } catch { } }
        for (int i = textColors.Count - 1; i >= 0; i--) { var x = textColors[i]; try { if (Alive(x.t)) { x.t.color = x.value; x.t.ForceMeshUpdate(false, false); } } catch { } }
        hidden.Clear(); hiddenSet.Clear(); shown.Clear(); floats.Clear(); colors.Clear(); spriteColors.Clear(); textures.Clear(); spriteSwaps.Clear();
        positions.Clear(); scales.Clear(); textColors.Clear(); switched.Clear(); keywords.Clear();
    }
}

/// <summary>Renderer-Listen von Teilbäumen. Neu eingelesen in jedem Bild, in dem sich die Zahl der Kinder an der
/// Wurzel oder der Aktiv-Zustand geändert hat, sonst spätestens alle 8 Bilder. Ein neues Kind tief im Baum ist
/// damit höchstens 8 Bilder lang ungeschützt; die betroffenen Bäume (Knöpfe, Pfeile) bekommen neue Kinder nur
/// beim Anlegen, und das fällt mit einer Änderung der Kinderzahl zusammen.</summary>
internal static unsafe class Trees
{
    private sealed class Entry { public GameObject Go; public Transform T; public Renderer[] List = Array.Empty<Renderer>(); public int Frame = int.MinValue / 2; public int Children, Total; }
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
        // Der Eintrag hält das Objekt fest, seine Adresse bleibt damit eindeutig.
        if (!cache.TryGetValue(go.Pointer, out var e)) cache[go.Pointer] = e = new Entry { Go = go, T = go.transform };
        // Kommt irgendwo in der Hierarchie etwas dazu, wird sofort neu gelesen, sonst alle 8 Bilder (neue Komponenten).
        int children = e.T.Kids(), total = e.T.AllKids();
        if (frame - e.Frame >= 8 || e.Children != children || e.Total != total)
        {
            var arr = go.GetComponentsInChildren<Renderer>(true);
            // Beim ersten Mal versetzt einreihen, damit nicht alle Bäume im selben Bild neu gelesen werden.
            e.Frame = e.Frame < 0 ? frame - (cache.Count & 7) : frame;
            e.Children = children;
            e.Total = total;
            // meist unverändert: dann bleibt die Liste
            IntPtr* items = (IntPtr*)(arr.Pointer + 4 * IntPtr.Size);
            bool same = arr.Length == e.List.Length;
            for (int i = 0; same && i < e.List.Length; i++) same = !ReferenceEquals(e.List[i], null) && e.List[i].Pointer == items[i];
            if (!same)
            {
                var list = new Renderer[arr.Length];
                for (int i = 0; i < list.Length; i++) list[i] = arr[i];
                e.List = list;
            }
        }
        return e.List;
    }

    internal static void Hide(GameObject go)
    {
        if (!PassState.Alive(go) || !go.IsInScene()) return;
        foreach (var r in Of(go)) PassState.Hide(r);
    }

    internal static void Hide(Component c)
    {
        if (PassState.Alive(c) && c.IsInScene()) Hide(c.gameObject);
    }
}
