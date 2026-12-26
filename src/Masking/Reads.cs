// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Lesezugriffe, die der öffentliche Durchgang in jedem Bild für dieselben Objekte braucht (Texte, Kindernamen,
// Aufgabenzahl). Über die Interop-Schicht legt jeder davon einen neuen String an; hier wird in jedem Bild nur geprüft,
// ob noch derselbe Il2Cpp-Wert dasteht, und der String nur bei einer Änderung neu gebildet. Eine Änderung wirkt
// deshalb weiter im selben Bild.
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static unsafe class Texts
{
    private static readonly int textAt = Native.Offset<TMP_Text>("m_text"), dirtyAt = Native.Offset<TMP_Text>("m_IsTextBackingStringDirty"),
        colorAt = Native.Offset<TMP_Text>("m_fontColor");
    // Il2Cpp-String -> verwalteter String. Das Handle hält den Il2Cpp-String fest, seine Adresse kann also nicht neu
    // vergeben werden, solange sie hier Schlüssel ist.
    private static readonly Dictionary<IntPtr, (string text, IntPtr handle)> known = new();

    /// <summary>text.text ?? "".</summary>
    internal static string Of(TMP_Text t)
    {
        IntPtr p = Native.Ptr(t);
        if (p == IntPtr.Zero || textAt == 0 || dirtyAt == 0 || *(byte*)(p + dirtyAt) != 0) return t.text ?? "";
        IntPtr s = *(IntPtr*)(p + textAt);
        if (s == IntPtr.Zero) return "";
        if (known.TryGetValue(s, out var hit)) return hit.text;
        if (known.Count >= 512) Clear();
        string text = IL2CPP.Il2CppStringToManaged(s) ?? "";
        known[s] = (text, IL2CPP.il2cpp_gchandle_new(s, false));
        return text;
    }

    /// <summary>text.color.</summary>
    internal static Color ColorOf(TMP_Text t)
    {
        IntPtr p = Native.Ptr(t);
        return p != IntPtr.Zero && colorAt != 0 ? *(Color*)(p + colorAt) : t.color;
    }

    internal static void Clear()
    {
        foreach (var x in known.Values) IL2CPP.il2cpp_gchandle_free(x.handle);
        known.Clear();
    }
}

/// <summary>Kinder eines Objekts mit Namen. Welche Kinder da sind, wird bei jeder Abfrage geprüft. Der Name eines neuen
/// Kindes wird sofort gelesen und danach alle 8 Bilder erneut (ein Name, der erst später gesetzt wird, z. B. direkt
/// nach dem Kopieren einer Vorlage, liegt damit in den ersten 8 Bildern nie länger als ein Bild falsch).</summary>
internal sealed class Children
{
    private struct Kid { public IntPtr Ptr; public Transform T; public string Name; public int Since; }

    private static readonly Dictionary<IntPtr, Children> cache = new();

    private readonly Transform parent;       // hält den Schlüssel fest
    private Kid[] kids = Array.Empty<Kid>();
    private int checkedFrame = -1;
    internal int Count { get; private set; }

    private Children(Transform t) { parent = t; }

    internal Transform this[int i] => kids[i].T;
    internal string Name(int i) => kids[i].Name;

    internal static void Clear() => cache.Clear();

    /// <summary>Namen der direkten Kinder einer Vorlage.</summary>
    internal static HashSet<string> NamesOf(Transform t)
    {
        var set = new HashSet<string>();
        for (int i = 0, n = t.childCount; i < n; i++) set.Add(t.GetChild(i).name);
        return set;
    }

    /// <summary>Stand dieses Bildes; <paramref name="t"/> muss leben.</summary>
    internal static Children Of(Transform t)
    {
        if (!cache.TryGetValue(t.Pointer, out var c))
        {
            if (cache.Count > 512) cache.Clear();
            cache[t.Pointer] = c = new Children(t);
        }
        c.Check();
        return c;
    }

    private void Check()
    {
        int frame = MaskRunner.Frame, n = parent.Kids();
        if (n > kids.Length) Array.Resize(ref kids, Math.Max(n, 8));
        for (int i = 0; i < n; i++)
        {
            IntPtr p = parent.KidPtr(i);
            ref var k = ref kids[i];
            if (k.Ptr != p)
            {
                // Beim Umsortieren steht das Kind woanders: neu lesen ist dann nur etwas Arbeit, nie falsch.
                k.T = parent.GetChild(i);
                k.Ptr = p;
                k.Since = frame;
                k.Name = k.T.name;
            }
            else if (frame != checkedFrame && (frame - k.Since < 8 || ((frame - k.Since) & 7) == 0)) k.Name = k.T.name;
        }
        for (int i = n; i < Count; i++) kids[i] = default;
        Count = n;
        checkedFrame = frame;
    }
}
