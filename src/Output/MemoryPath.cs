// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Rückfallweg über den Hauptspeicher, unabhängig von der Grafik-API: Hauptthread verkleinert das Bild per
// Graphics.Blit (höchstens 960x540), liest es mit ReadPixels und reicht es höchstens 15-mal je Sekunde an
// das Fenster, das es per StretchDIBits malt. ReadPixels wartet auf die Grafikkarte; deshalb nur verkleinert
// und mit verringerter Rate. Die Pixel werden direkt aus dem nativen Texturspeicher kopiert
// (GetWritableImageData), damit pro Bild kein Il2Cpp-Array entsteht.
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace UnknownsSmokescreen.Output;

internal sealed unsafe class MemoryPath
{
    internal const int MaxW = 960, MaxH = 540, IntervalMs = 66;
    private RenderTexture small;
    private Texture2D cpu;
    private byte[] buffer;
    private long nextTick;
    private int w, h;
    internal int ForceFail;
    internal long Frames;
    internal string Info => small == null ? "no frame yet" : $"{w}x{h}, at most {1000 / IntervalMs} frames/s";

    /// <summary>true, wenn ein Bild ans Fenster ging. Wirft bei Fehlern.</summary>
    internal bool Tick(RenderTexture src, int srcW, int srcH, StreamWindow window)
    {
        long now = Environment.TickCount64;
        if (now < nextTick) return false;
        nextTick = now + IntervalMs;
        if (ForceFail != 0) throw new InvalidOperationException("forced failure (test)");

        float scale = Math.Min(1f, Math.Min((float)MaxW / srcW, (float)MaxH / srcH));
        int tw = Math.Max(16, (int)(srcW * scale)), th = Math.Max(16, (int)(srcH * scale));
        if (!Alive(small) || !Alive(cpu) || tw != w || th != h) Build(tw, th);
        if (!small.IsCreated() && !small.Create()) throw new InvalidOperationException("RenderTexture.Create failed");

        var previous = RenderTexture.active;
        try
        {
            Graphics.Blit(src, small);
            RenderTexture.active = small;
            cpu.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        }
        finally { RenderTexture.active = previous; }

        int bytes = checked(w * h * 4);
        if (buffer == null || buffer.Length != bytes) buffer = new byte[bytes];
        IntPtr data = WritableImageData(cpu);
        if (data != IntPtr.Zero)
        {
            long size = (long)cpu.GetRawImageDataSize();
            if (size < bytes) throw new InvalidOperationException($"pixel memory invalid ({size} < {bytes})");
            Convert((uint*)data, bytes);
        }
        else
        {
            // Rückfall ohne GetWritableImageData: Il2Cpp-Array je Bild (höchstens 15-mal je Sekunde).
            var raw = cpu.GetRawTextureData();
            if (raw == null || raw.Length < bytes) throw new InvalidOperationException($"pixel memory invalid ({raw?.Length ?? 0} < {bytes})");
            fixed (byte* sp = (byte[])raw) Convert((uint*)sp, bytes);
        }
        buffer = window.SubmitMemoryFrame(buffer, w, h);
        Frames++;
        return true;
    }

    // RGBA -> BGRA (GDI), Alpha voll. Zeilen bleiben unten-zuerst, wie die DIB es erwartet.
    private void Convert(uint* s, int bytes)
    {
        fixed (byte* dp = buffer)
        {
            uint* d = (uint*)dp;
            int n = bytes / 4;
            for (int i = 0; i < n; i++)
            {
                uint p = s[i];
                d[i] = 0xFF000000u | ((p & 0xFFu) << 16) | (p & 0xFF00u) | ((p >> 16) & 0xFFu);
            }
        }
    }

    // Texture2D.GetWritableImageData gibt es im Spiel, aber nicht im Referenzpaket AmongUs.GameLibs.Steam
    // 2024.10.29. Deshalb einmal per Reflection gesucht; fehlt sie, gilt der Rückfall über GetRawTextureData.
    private static Func<Texture2D, int, IntPtr> writable;
    private static bool writableSearched;
    private static IntPtr WritableImageData(Texture2D tex)
    {
        if (!writableSearched)
        {
            writableSearched = true;
            try
            {
                var m = typeof(Texture2D).GetMethod("GetWritableImageData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(int) }, null);
                if (m != null && m.ReturnType == typeof(IntPtr))
                    writable = (Func<Texture2D, int, IntPtr>)Delegate.CreateDelegate(typeof(Func<Texture2D, int, IntPtr>), m);
            }
            catch { writable = null; }
        }
        return writable == null ? IntPtr.Zero : writable(tex, 0);
    }

    private static bool Alive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o.m_CachedPtr != IntPtr.Zero;

    private void Build(int tw, int th)
    {
        Dispose();
        small = new RenderTexture(tw, th, 0, RenderTextureFormat.ARGB32) { useMipMap = false, antiAliasing = 1, hideFlags = HideFlags.HideAndDontSave };
        if (!small.Create()) throw new InvalidOperationException("RenderTexture.Create failed");
        cpu = new Texture2D(tw, th, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        w = tw; h = th;
    }

    internal void Dispose()
    {
        if (Alive(small)) { small.Release(); UnityEngine.Object.Destroy(small); }
        if (Alive(cpu)) UnityEngine.Object.Destroy(cpu);
        small = null; cpu = null; w = h = 0;
    }
}
