// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Hauptweg auf der Grafikkarte: D3D11-GDI-Interop. Alles, was den D3D11-Gerätekontext berührt, läuft
// ausschließlich auf Unitys Render-Thread im Rückruf von GL.IssuePluginEvent (dort benutzt Unity den
// Immediate Context gerade nicht). Pro Bild:
//   CopyResource(eigene Kopie -> GDI-kompatible Textur), IDXGISurface1::GetDC, BitBlt in das Stream-Fenster,
//   ReleaseDC.
// Warum keine eigene Swapchain (am 09.12.2026 gemessen): Das Blt-Modell (DXGI_SWAP_EFFECT_DISCARD)
// verwirft jedes Present mit DXGI_STATUS_OCCLUDED, sobald das Fenster verdeckt ist, also genau hinter dem Spiel.
// Das Flip-Modell präsentiert zwar, sein Bild sieht aber OBS' Standardweg BitBlt nicht, und es fehlt unter
// Windows 7. GDI-Interop schreibt in die GDI-Umleitungsfläche des Fensters: BitBlt, PrintWindow und
// Windows.Graphics.Capture sehen das Bild auch verdeckt; verfügbar seit DXGI 1.1 (Windows 7).
// Vtable-Plätze nach d3d11.h / dxgi.h. COM-Methoden und der Unity-Rückruf (UNITY_INTERFACE_API) sind in
// 32 Bit __stdcall.
using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace UnknownsSmokescreen.Output;

internal static unsafe class GpuPath
{
    internal const int KindPresent = 1, KindRelease = 2;
    private const int DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005), DXGI_ERROR_DEVICE_RESET = unchecked((int)0x887A0007),
        DXGI_ERROR_DEVICE_HUNG = unchecked((int)0x887A0006);
    internal const int E_FORCED = unchecked((int)0xA0050001), E_FORMAT = unchecked((int)0xA0050003), E_GDI = unchecked((int)0xA0050004);
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;

    private static readonly Guid IID_IDXGISurface1 = new("4AE63092-6327-4C1B-80AE-BFE12EA32B86");

    [StructLayout(LayoutKind.Sequential)]
    private struct TexDesc { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc; }

    // Vom Hauptthread geschrieben, vom Render-Thread gelesen.
    internal static volatile int Epoch;
    internal static volatile StreamWindow Target;
    internal static volatile int ForceFail;
    private static readonly ConcurrentQueue<IntPtr> pendingSources = new();

    // Vom Render-Thread geschrieben.
    private static int failCode;
    private static string failText;
    internal static long Presented, Skipped;
    internal static volatile int ReleasedEpoch = -1;
    internal static volatile string Info = "no frame yet";
    private static readonly ConcurrentQueue<string> logQueue = new();

    // Nur auf dem Render-Thread benutzt.
    private static IntPtr source, device, context, gdiTexture, gdiSurface;
    private static uint texW, texH;
    private static bool deviceLogged;

    internal static int FailCode => Volatile.Read(ref failCode);
    internal static string FailText => Volatile.Read(ref failText);
    internal static bool TryDequeueLog(out string s) => logQueue.TryDequeue(out s);

    internal static void ResetFailure()
    {
        Volatile.Write(ref failText, null);
        Volatile.Write(ref failCode, 0);
    }

    /// <summary>Hauptthread: neue Quelltextur (bereits AddRef). Die alte gibt der Render-Thread frei.</summary>
    internal static void SetSource(IntPtr nativeTexture) => pendingSources.Enqueue(nativeTexture);

    private static readonly IntPtr callback = (IntPtr)(delegate* unmanaged[Stdcall]<int, void>)&OnRenderEvent;
    internal static void Issue(int kind, int epoch) =>
        UnityEngine.GL.IssuePluginEvent(callback, (kind << 28) | (epoch & 0x0FFFFFF));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static void OnRenderEvent(int id)
    {
        int kind = (id >> 28) & 0xF, ep = id & 0x0FFFFFF;
        try
        {
            DrainSources();
            if (kind == KindRelease)
            {
                ReleaseAll();
                ReleasedEpoch = ep;
                return;
            }
            if (kind != KindPresent || FailCode != 0 || ep != (Epoch & 0x0FFFFFF) || source == IntPtr.Zero) return;
            PresentFrame(ep);
        }
        catch (Exception e)
        {
            Fail(e is ComFailure c ? c.Code : (e.HResult != 0 ? e.HResult : unchecked((int)0x80004005)), e.Message);
            try { ReleaseTarget(); } catch { }
        }
    }

    private sealed class ComFailure : Exception
    {
        internal readonly int Code;
        internal ComFailure(int code, string what) : base($"{what} (0x{code:X8})") => Code = code;
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new ComFailure(hr, what);
    }

    private static void Fail(int code, string text)
    {
        Volatile.Write(ref failText, text);
        Volatile.Write(ref failCode, code == 0 ? unchecked((int)0x80004005) : code);
        logQueue.Enqueue("GPU path failed: " + text);
    }

    private static IntPtr Slot(IntPtr obj, int index) => (*(IntPtr**)obj)[index];
    private static void Release(ref IntPtr obj)
    {
        if (obj != IntPtr.Zero) Marshal.Release(obj);
        obj = IntPtr.Zero;
    }

    private static void DrainSources()
    {
        while (pendingSources.TryDequeue(out var p))
        {
            Release(ref source);
            source = p;
        }
    }

    private static void PresentFrame(int ep)
    {
        if (ForceFail != 0) throw new ComFailure(E_FORCED, "forced failure (test)");
        var window = Target;
        IntPtr hwnd = window?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero || Win32.IsWindow(hwnd) == 0) { Interlocked.Increment(ref Skipped); return; } // Hauptthread baut das Fenster neu

        TexDesc d;
        ((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, void>)Slot(source, 10))(source, &d);
        // GDI-kompatibel ist nur B8G8R8A8_UNORM; CopyResource verlangt dieselbe Formatfamilie.
        if (!(d.Format is 87 or 90 or 91) || d.SampleCount != 1 || d.ArraySize != 1 || d.MipLevels != 1 || d.Width == 0 || d.Height == 0)
            throw new ComFailure(E_FORMAT, $"source texture not copyable (format {d.Format}, {d.Width}x{d.Height}, MSAA {d.SampleCount}, mips {d.MipLevels})");

        IntPtr dev;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)Slot(source, 3))(source, &dev); // GetDevice, AddRef
        try
        {
            if (gdiTexture != IntPtr.Zero && dev != device) ReleaseTarget();
            if (gdiTexture == IntPtr.Zero || d.Width != texW || d.Height != texH) CreateTarget(dev, d.Width, d.Height);
        }
        finally { Marshal.Release(dev); }

        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Slot(context, 47))(context, gdiTexture, source); // CopyResource

        IntPtr surfaceDc;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(gdiSurface, 11))(gdiSurface, 0, &surfaceDc); // GetDC(discard=false)
        if (hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET || hr == DXGI_ERROR_DEVICE_HUNG)
        {
            int reason = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(device, 39))(device); // GetDeviceRemovedReason
            throw new ComFailure(hr, $"device lost, reason 0x{reason:X8}");
        }
        Check(hr, "IDXGISurface1::GetDC");
        bool drawn = false;
        try
        {
            // Erst nach dem Zeichnen prüfen, ob inzwischen das Standbild gilt (siehe unten).
            IntPtr windowDc = Win32.GetDC(hwnd);
            if (windowDc != IntPtr.Zero)
            {
                try
                {
                    Win32.GetClientRect(hwnd, out var rc);
                    int cw = rc.Right, ch = rc.Bottom;
                    if (cw > 0 && ch > 0)
                    {
                        if (cw == (int)texW && ch == (int)texH)
                            drawn = Win32.BitBlt(windowDc, 0, 0, cw, ch, surfaceDc, 0, 0, 0x00CC0020) != 0;
                        else
                        {
                            Win32.SetStretchBltMode(windowDc, 4); // HALFTONE
                            Win32.SetBrushOrgEx(windowDc, 0, 0, IntPtr.Zero);
                            drawn = Win32.StretchBlt(windowDc, 0, 0, cw, ch, surfaceDc, 0, 0, (int)texW, (int)texH, 0x00CC0020) != 0;
                        }
                    }
                }
                finally { Win32.ReleaseDC(hwnd, windowDc); }
            }
        }
        finally
        {
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(gdiSurface, 12))(gdiSurface, IntPtr.Zero), "IDXGISurface1::ReleaseDC");
        }
        if (!drawn) { Interlocked.Increment(ref Skipped); return; }
        Interlocked.Increment(ref Presented);
        window.MarkFrame();
        // Kam der Wechsel auf Standbild während dieses Bildes, sofort wieder übermalen.
        if (ep != (Epoch & 0x0FFFFFF)) window.RequestRepaint();
    }

    private static void CreateTarget(IntPtr dev, uint w, uint h)
    {
        ReleaseTarget();
        if (!deviceLogged)
        {
            deviceLogged = true;
            uint flags = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(dev, 38))(dev); // GetCreationFlags
            int level = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(dev, 37))(dev); // GetFeatureLevel
            logQueue.Enqueue($"D3D11 device: flags 0x{flags:X}, feature level 0x{level:X}, BGRA {((flags & D3D11_CREATE_DEVICE_BGRA_SUPPORT) != 0 ? "yes" : "no")}");
        }
        var desc = new TexDesc
        {
            Width = w, Height = h, MipLevels = 1, ArraySize = 1, Format = 87, SampleCount = 1,
            Usage = 0, BindFlags = 0x20, CpuAccess = 0, Misc = 0x200, // RENDER_TARGET, GDI_COMPATIBLE
        };
        IntPtr tex = IntPtr.Zero, ctx;
        try
        {
            Check(((delegate* unmanaged[Stdcall]<IntPtr, TexDesc*, IntPtr, IntPtr*, int>)Slot(dev, 5))(dev, &desc, IntPtr.Zero, &tex), "CreateTexture2D (GDI compatible)");
            Guid iid = IID_IDXGISurface1;
            Check(Marshal.QueryInterface(tex, ref iid, out gdiSurface), "QueryInterface IDXGISurface1");
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)Slot(dev, 40))(dev, &ctx); // GetImmediateContext, AddRef
            context = ctx;
            gdiTexture = tex; tex = IntPtr.Zero;
            Marshal.AddRef(dev);
            device = dev;
            texW = w; texH = h;
            Info = $"GDI interop {w}x{h}";
            logQueue.Enqueue($"GDI compatible texture created: {w}x{h}");
        }
        catch { Release(ref tex); ReleaseTarget(); throw; }
    }

    private static void ReleaseTarget()
    {
        Release(ref gdiSurface); Release(ref gdiTexture); Release(ref context); Release(ref device);
        texW = texH = 0;
    }

    private static void ReleaseAll()
    {
        ReleaseTarget();
        Release(ref source);
    }
}
