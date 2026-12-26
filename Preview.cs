// Unknown's Smokescreen - Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Kleines Bild im F3-Menü: was gerade im Stream-Fenster steht. Kopiert wird genau die Textur, die der Controller in
// diesem Bild an die Ausgabe gegeben hat, höchstens zehnmal je Sekunde und nur bei offenem Menü.
using System;
using UnityEngine;
using UnknownsSmokescreen.Masking;
using UnknownsSmokescreen.Output;

namespace UnknownsSmokescreen;

internal static class Preview
{
    private const long IntervalMs = 100;
    private const int Width = 640;                      // doppelt so breit wie im Menü, das glättet

    private static RenderTexture small;
    private static long nextAt;
    private static int smallH;
    private static bool filled;

    private static GUIStyle frame, picture, word;
    private static Texture2D gray;
    private static GUIContent content;
    private static IntPtr contentOf;
    private static int warned;

    /// <summary>Bildfläche geteilt durch Breite, für die Höhe im Menü.</summary>
    internal static float Ratio => Mathf.Clamp(Screen.height / (float)Math.Max(1, Screen.width), 0.3f, 0.8f);

    /// <summary>Nach jeder Übergabe an das Stream-Fenster.</summary>
    internal static void Take(RenderTexture rt)
    {
        if (!SmokescreenGui.Open) return;
        long now = Environment.TickCount64;
        if (now < nextAt) return;
        nextAt = now + IntervalMs;
        try
        {
            int h = Math.Max(16, (int)(Width * Ratio));
            if (!PassState.Alive(small) || smallH != h || !small.IsCreated())
            {
                Release();
                // ohne Alpha: IMGUI würde das Bild sonst mit dem Hintergrund mischen
                small = new RenderTexture(Width, h, 0, RenderTextureFormat.RGB111110Float) { name = "SmokescreenPreview", hideFlags = HideFlags.HideAndDontSave };
                small.Create();
                smallH = h;
            }
            var previous = RenderTexture.active;
            Graphics.Blit(rt, small);
            RenderTexture.active = previous;
            filled = true;
        }
        catch (Exception e) { Fail(e); }
    }

    internal static void Release()
    {
        if (PassState.Alive(small)) { small.Release(); UnityEngine.Object.Destroy(small); }
        small = null;
        filled = false;
        nextAt = 0;
    }

    /// <summary>Zeichnet die Vorschau in <paramref name="r"/> (aus OnGUI).</summary>
    internal static void Draw(Rect r, float s)
    {
        var o = StreamController.Output;
        bool on = StreamController.Active && o != null;
        bool still = !on || StreamController.Paused || StreamController.LastStillReason != null || o.ShowingStill || !filled || !PassState.Alive(small);
        try
        {
            Styles(s);
            GUI.Box(r, GUIContent.none, frame);
            if (still) GUI.Label(r, !on ? "Stream window off" : StreamController.Paused ? StreamWindow.PausedText : StreamWindow.WaitText, word);
            else
            {
                if (content == null || contentOf != small.Pointer) { content = new GUIContent("", small, ""); contentOf = small.Pointer; }
                GUI.Label(r, content, picture);
            }
        }
        catch (Exception e) { Fail(e); }
    }

    private static void Styles(float s)
    {
        if (!PassState.Alive(gray))
        {
            gray = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            gray.SetPixel(0, 0, new Color(0x20 / 255f, 0x24 / 255f, 0x28 / 255f, 1f));      // Farben des Standbilds (StreamWindow.DrawStill)
            gray.Apply();
            frame = null;
        }
        int size = (int)(18 * s);
        if (frame != null && word.fontSize == size) return;
        frame = new GUIStyle(GUI.skin.box);
        frame.normal.background = gray;
        word = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = TextAnchor.MiddleCenter };
        word.normal.textColor = new Color(0x9A / 255f, 0xA3 / 255f, 0xAD / 255f);
        picture = new GUIStyle(GUI.skin.label) { imagePosition = ImagePosition.ImageOnly, alignment = TextAnchor.MiddleCenter };
        var p = picture.padding;
        p.left = p.right = p.top = p.bottom = 0;
    }

    private static void Fail(Exception e)
    {
        if (warned++ < 3) SmokescreenPlugin.Logger.LogWarning("Preview: " + e.Message);
        filled = false;
    }
}
