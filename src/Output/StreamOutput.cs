// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Baustein "Ausgabe": bringt eine beliebige RenderTexture in ein eigenes Stream-Fenster, das OBS per
// Fensteraufnahme erfasst. Weiß nichts über Rollen.
//
// Benutzung (nur Hauptthread):
//   var output = new StreamOutput(log.LogInfo, log.LogWarning);
//   output.Present(rt);    // einmal je Bild, NACHDEM rt für dieses Bild fertig gerendert ist
//                          // (z. B. OnPostRender der letzten Kamera oder Ende des Bildes);
//                          // null = kein gültiges Bild, das Fenster zeigt das Standbild
//   output.Status          // Zustand als Text (Weg, Grund, Zähler)
//   output.Shutdown();     // sauber herunterfahren
//
// Rückfallkette: Grafikkarte (D3D11-GDI-Interop auf dem Render-Thread) -> Hauptspeicher (ReadPixels,
// verkleinert, höchstens 15 Bilder/s) -> Standbild. Im Zweifel Standbild: ohne gültiges, frisches Bild
// (Start, null, Fehler, mehr als 1 s kein neues Bild) malt das Fenster selbst das neutrale Standbild.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnknownsSmokescreen.Output;

public sealed class StreamOutput : IDisposable
{
    private readonly Action<string> info, warn;
    private readonly bool gpuAllowed, memoryAllowed;
    private readonly bool gpuSupported;
    private readonly bool flip;
    private StreamWindow window;
    private long windowRetryAt;
    private int windowLosses;
    private OutputMode current = OutputMode.Still;
    // Epoche je Prozess fortlaufend (statisch), damit nach Shutdown und neuer Instanz kein noch eingereihtes
    // Render-Ereignis einer früheren Instanz mit gleicher Nummer gilt.
    private static int epochCounter;
    private int epoch = Interlocked.Add(ref epochCounter, 1000);
    private RenderTexture own;
    private int ownW, ownH, sizeW, sizeH;
    private readonly MemoryPath memory = new();
    private bool gpuDisabled, memoryFailed, shutdown;
    private long gpuRetryAt;
    private int gpuFailures;
    private string reason = "start";
    private string lastInvalidReason;
    private long frames;
    private readonly ConcurrentQueue<string> windowLog = new();

    /// <summary>Weg, der gerade läuft.</summary>
    public string PathName => current switch
    {
        OutputMode.Gpu => "GPU",
        OutputMode.Memory => "memory",
        _ => "still image",
    };

    /// <summary>Zustand als eine Zeile Text für Log und Zustandsanzeige.</summary>
    public string Status => current switch
    {
        OutputMode.Gpu => $"Path: GPU ({GpuPath.Info}), {Interlocked.Read(ref GpuPath.Presented)} frames, {Interlocked.Read(ref GpuPath.Skipped)} skipped",
        OutputMode.Memory => $"Path: memory ({memory.Info}), {memory.Frames} frames; reason: {reason}",
        _ => $"Path: still image; reason: {reason}",
    } + (window?.ShowingStill == true && current != OutputMode.Still ? " (showing still image: no fresh frame)" : "")
      + (CompositionOff ? " WARNING: desktop composition is off, do not cover the stream window" : "");

    /// <summary>
    /// true, wenn Windows ohne Desktopkomposition läuft (nur Vista/7 mit Basis-Design möglich). Dann hat ein
    /// verdecktes Fenster keine eigene Bildfläche und eine BitBlt-Aufnahme liest, was auf dem Bildschirm darüber
    /// liegt, also womöglich das Spiel. Der Baustein kann das nicht verhindern, nur melden.
    /// </summary>
    public bool CompositionOff { get; private set; }

    [DllImport("dwmapi.dll")] private static extern int DwmIsCompositionEnabled(out int enabled);

    private static bool CheckCompositionOff()
    {
        try
        {
            var v = Environment.OSVersion.Version;
            if (v.Major > 6 || (v.Major == 6 && v.Minor >= 2)) return false; // ab Windows 8 immer an
            return DwmIsCompositionEnabled(out int on) >= 0 && on == 0;
        }
        catch { return false; } // dwmapi fehlt (XP, manche Wine-Präfixe): keine Aussage möglich
    }

    public IntPtr WindowHandle => window?.Handle ?? IntPtr.Zero;

    /// <summary>Höchstens so viele Übergaben je Sekunde auf dem Grafikweg (0 = jedes Bild).</summary>
    public int MaxFramesPerSecond { get; set; }
    private long lastGpuPresent, throttled;

    /// <summary>Kurzname des laufenden Wegs: "gpu", "memory" oder "still".</summary>
    public string PathKey => current switch { OutputMode.Gpu => "gpu", OutputMode.Memory => "memory", _ => "still" };

    /// <summary>Letzter Grund für Standbild oder Wegwechsel.</summary>
    public string Reason => reason;

    /// <summary>true, solange das Fenster das Standbild zeigt (auch kurz nach einem Wegwechsel).</summary>
    public bool ShowingStill => window?.ShowingStill ?? true;

    /// <summary>Holt das Stream-Fenster für <paramref name="ms"/> Millisekunden vor das Spiel (ohne Fokus),
    /// danach liegt es wieder dahinter. Damit lässt es sich in OBS leicht finden.</summary>
    public void ShowWindowBriefly(int ms = 5000)
    {
        if (shutdown || window == null || !window.Alive) return;
        window.ShowBriefly(ms);
        info($"[Output] stream window shown for {ms / 1000.0:0.#} s");
    }

    public StreamOutput(Action<string> info, Action<string> warn, bool allowGpu = true, bool allowMemory = true)
    {
        this.info = info ?? (_ => { });
        this.warn = warn ?? this.info;
        gpuAllowed = allowGpu;
        memoryAllowed = allowMemory;
        var api = SystemInfo.graphicsDeviceType;
        gpuSupported = api == GraphicsDeviceType.Direct3D11 && Environment.OSVersion.Platform == PlatformID.Win32NT;
        flip = SystemInfo.graphicsUVStartsAtTop;
        if (!gpuSupported) reason = $"graphics API {api} instead of Direct3D11";
        CompositionOff = CheckCompositionOff();
        if (CompositionOff) this.warn("[Output] Desktop composition is off: a window capture of the covered stream window can show the screen above it. Keep the stream window visible or turn on Aero.");
        this.info($"[Output] start: API {api}, process {IntPtr.Size * 8} bit, GPU path {(gpuSupported && gpuAllowed ? "possible" : "off")}, memory path {(memoryAllowed ? "possible" : "off")}");
        CreateWindow(1280, 720);
    }

    /// <summary>Einmal je Bild aufrufen. null (oder zerstörte Textur) zeigt das Standbild.</summary>
    public void Present(RenderTexture rt)
    {
        if (shutdown) return;
        FlushLogs();
        if (!EnsureWindow()) { Enter(OutputMode.Still, "no stream window"); return; }
        if (!Alive(rt)) { Invalid("no valid frame"); return; }
        int w = rt.width, h = rt.height;
        if (w < 16 || h < 16 || w > 16384 || h > 16384) { Invalid($"invalid frame size {w}x{h}"); return; }
        lastInvalidReason = null;
        frames++;
        CheckGpuFailure();
        OutputMode want = Choose();
        if (want != current) Enter(want, reason);
        if (w != sizeW || h != sizeH) { sizeW = w; sizeH = h; window.RequestClientSize(w, h); }
        if (current == OutputMode.Gpu && MaxFramesPerSecond > 0)
        {
            // Bildratengrenze für den Grafikweg: zwischen zwei Übergaben bleibt das letzte öffentliche Bild stehen.
            long now = Stopwatch.GetTimestamp();
            if (now - lastGpuPresent < Stopwatch.Frequency / MaxFramesPerSecond) { throttled++; return; }
            lastGpuPresent = now;
        }
        switch (current)
        {
            case OutputMode.Gpu:
                try { PresentGpu(rt, w, h); }
                catch (Exception e) { GpuFailed(unchecked((int)0x80004005), "main thread: " + e.Message, false); }
                break;
            case OutputMode.Memory:
                try { memory.Tick(rt, w, h, window); }
                catch (Exception e)
                {
                    memoryFailed = true;
                    warn("[Output] memory path failed: " + e.Message);
                    reason = "memory path failed: " + e.Message;
                    Enter(OutputMode.Still, reason);
                }
                break;
        }
    }

    /// <summary>Gleichbedeutend mit Present(null).</summary>
    public void PresentInvalid(string why = null) => Invalid(why ?? "no valid frame");

    /// <summary>Nur für Tests: "gpu", "memory" oder "window".</summary>
    public void ForceFailure(string what)
    {
        switch (what)
        {
            case "gpu": GpuPath.ForceFail = 1; break;
            case "memory": memory.ForceFail = 1; break;
            case "window": window?.DestroyForTest(); break;
        }
        info($"[Output] test: forced failure '{what}'");
    }

    public void Shutdown()
    {
        if (shutdown) return;
        shutdown = true;
        Enter(OutputMode.Still, "shut down");
        try
        {
            GpuPath.Issue(GpuPath.KindRelease, epoch);
            var sw = Stopwatch.StartNew();
            while (GpuPath.ReleasedEpoch != (epoch & 0x0FFFFFF) && sw.ElapsedMilliseconds < 500) Thread.Sleep(1);
        }
        catch (Exception e) { warn("[Output] release on the render thread: " + e.Message); }
        window?.Close(1000);
        GpuPath.Target = null;
        if (Alive(own)) { own.Release(); UnityEngine.Object.Destroy(own); }
        own = null;
        try { memory.Dispose(); } catch { }
        FlushLogs();
        info("[Output] shut down");
    }

    public void Dispose() => Shutdown();

    // ------------------------------------------------------------------------------------------------

    private OutputMode Choose()
    {
        if (gpuSupported && gpuAllowed && !gpuDisabled && Environment.TickCount64 >= gpuRetryAt) return OutputMode.Gpu;
        if (memoryAllowed && !memoryFailed) return OutputMode.Memory;
        return OutputMode.Still;
    }

    private void Enter(OutputMode mode, string why)
    {
        if (mode == current) return;
        var old = current;
        current = mode;
        epoch = Interlocked.Increment(ref epochCounter);
        GpuPath.Epoch = epoch;
        window?.SetMode(mode);
        if (mode == OutputMode.Gpu) GpuPath.ResetFailure();
        if (old == OutputMode.Gpu) GpuPath.Issue(GpuPath.KindRelease, epoch);
        string msg = $"[Output] path: {PathName}" + (mode == OutputMode.Gpu ? "" : $" (reason: {why})");
        if (mode == OutputMode.Gpu) info(msg); else warn(msg);
    }

    private void Invalid(string why)
    {
        if (current != OutputMode.Still)
        {
            current = OutputMode.Still;
            epoch = Interlocked.Increment(ref epochCounter);
            GpuPath.Epoch = epoch;
            window?.SetMode(OutputMode.Still);
        }
        reason = why;
        if (lastInvalidReason != why) { lastInvalidReason = why; info("[Output] still image: " + why); }
    }

    private void CheckGpuFailure()
    {
        int code = GpuPath.FailCode;
        if (code == 0 || current != OutputMode.Gpu) return;
        GpuFailed(code, GpuPath.FailText, true);
    }

    private void GpuFailed(int code, string text, bool fromRenderThread)
    {
        gpuFailures++;
        bool permanent = code == GpuPath.E_FORCED || code == GpuPath.E_FORMAT
            || code == unchecked((int)0x887A0005) || code == unchecked((int)0x887A0007) || code == unchecked((int)0x887A0006)
            || gpuFailures >= 3;
        if (permanent) gpuDisabled = true;
        else gpuRetryAt = Environment.TickCount64 + 5000;
        reason = $"GPU path failed: {text}" + (permanent ? "" : " (retry in 5 s)");
        warn($"[Output] {reason} [{(fromRenderThread ? "render thread" : "main thread")}, failure {gpuFailures}]");
        Enter(Choose(), reason);
    }

    private void PresentGpu(RenderTexture rt, int w, int h)
    {
        if (!Alive(own) || ownW != w || ownH != h || !own.IsCreated())
        {
            if (Alive(own)) { own.Release(); UnityEngine.Object.Destroy(own); }
            own = new RenderTexture(w, h, 0, RenderTextureFormat.BGRA32) { useMipMap = false, antiAliasing = 1, hideFlags = HideFlags.HideAndDontSave };
            if (!own.Create()) throw new InvalidOperationException("RenderTexture.Create failed");
            IntPtr native = own.GetNativeTexturePtr(); // synchronisiert einmal mit dem Render-Thread, nur hier
            if (native == IntPtr.Zero) throw new InvalidOperationException("GetNativeTexturePtr returned null");
            Marshal.AddRef(native);
            GpuPath.SetSource(native);
            ownW = w; ownH = h;
            info($"[Output] own copy {w}x{h} created");
        }
        // Eigene Kopie: feste Lebensdauer und festes Format (BGRA, GDI-kompatibel) für CopyResource. Unity legt
        // RenderTextures auf D3D unten-zuerst ab; gespiegelt kopiert liegt die Kopie oben-zuerst wie ein GDI-Bild.
        var previous = RenderTexture.active;
        if (flip) Graphics.Blit(rt, own, new Vector2(1f, -1f), new Vector2(0f, 1f));
        else Graphics.Blit(rt, own);
        RenderTexture.active = previous;
        GpuPath.Issue(GpuPath.KindPresent, epoch);
    }

    private bool EnsureWindow()
    {
        if (window != null && window.Alive) return true;
        long now = Environment.TickCount64;
        if (window != null)
        {
            windowLosses++;
            warn($"[Output] stream window lost ({windowLosses}), creating a new one");
            Enter(OutputMode.Still, "stream window lost");
            GpuPath.Issue(GpuPath.KindRelease, epoch);
            window = null;
            sizeW = sizeH = 0;
            windowRetryAt = now + 1000;
        }
        if (now < windowRetryAt || windowLosses > 5) return false;
        CreateWindow(sizeW > 0 ? sizeW : 1280, sizeH > 0 ? sizeH : 720);
        return window != null && window.Alive;
    }

    private void CreateWindow(int w, int h)
    {
        var win = new StreamWindow(w, h, s => windowLog.Enqueue(s));
        if (win.StartError != null || !win.Alive)
        {
            warn("[Output] stream window not created: " + (win.StartError ?? "unknown"));
            windowRetryAt = Environment.TickCount64 + 5000;
            windowLosses++;
            window = null;
            return;
        }
        window = win;
        GpuPath.Target = win;
        win.SetMode(current);
        FlushLogs();
    }

    private void FlushLogs()
    {
        while (windowLog.TryDequeue(out var s)) info("[Output] " + s);
        while (GpuPath.TryDequeueLog(out var s)) info("[Output] " + s);
    }

    private static bool Alive(UnityEngine.Object o) => !ReferenceEquals(o, null) && o.m_CachedPtr != IntPtr.Zero;
}
