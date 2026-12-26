// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Das Stream-Fenster: ein gewöhnliches Top-Level-Fenster auf einem eigenen Thread mit Nachrichtenschleife.
// Es nimmt nie den Fokus (WS_EX_NOACTIVATE, MA_NOACTIVATE, SW_SHOWNOACTIVATE), liegt deckungsgleich hinter der
// Bildfläche des Spiels und folgt ihr, bis der Nutzer es selbst an einen anderen Platz zieht.
// Inhalt kommt auf drei Arten hinein:
//   Grafikkarte: der Render-Thread blittet per D3D11-GDI-Interop in das Fenster; WM_PAINT malt dann nichts.
//   Hauptspeicher: StretchDIBits aus einem vom Hauptthread gelieferten Bild.
//   Standbild: GDI, neutraler Text. Gilt immer, wenn kein frisches gültiges Bild vorliegt.
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace UnknownsSmokescreen.Output;

internal enum OutputMode { Still = 0, Gpu = 1, Memory = 2 }

internal sealed unsafe class StreamWindow
{
    internal const string ClassName = "SmokescreenStreamWindow";
    internal const string Title = "Smokescreen Stream";
    private const uint WM_APP_SIZE = Win32.WM_APP + 1, WM_APP_REPAINT = Win32.WM_APP + 2, WM_APP_CLOSE = Win32.WM_APP + 3, WM_APP_SHOW = Win32.WM_APP + 5;
    private const int TimerWatchdog = 1, TimerShow = 2;
    // Ohne Rahmen: das Fenster entspricht immer genau der Auflösung des Spiels, damit das Bild 1:1 per BitBlt
    // hineingeht, und ragt nirgends hinter dem Spiel hervor, auch nicht auf einen Nachbarbildschirm.
    // Layered: in ein gewöhnliches Fenster zeichnet GDI nur, was auf einem Bildschirm liegt. Der Rest bliebe in der
    // Aufnahme auf einem alten Bild stehen. Ein Layered-Fenster hat immer seine ganze Fläche, auch ganz außerhalb.
    private const uint Style = Win32.WS_POPUP;
    private const uint ExStyle = Win32.WS_EX_NOACTIVATE | Win32.WS_EX_LAYERED;
    /// <summary>Ein Bild gilt so lange als frisch. Danach zeigt das Fenster das Standbild.</summary>
    internal const long StaleMs = 1000;

    private static StreamWindow active;
    private static IntPtr foundGame;
    private readonly Action<string> log;
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new(false);
    private volatile IntPtr hwnd;
    private volatile bool closing;
    private volatile int mode;
    private long lastFrameTick;
    private bool showingStill = true;
    private int wantW, wantH;
    private bool placedByUser, gameMinimized; // nur Fensterthread
    private readonly object gate = new();
    private byte[] memPixels, memSpare;
    private int memW, memH;
    private IntPtr stillBrush;

    internal IntPtr Handle => hwnd;
    internal bool Alive => hwnd != IntPtr.Zero && thread.IsAlive && Win32.IsWindow(hwnd) != 0;
    internal string StartError { get; private set; }
    internal OutputMode Mode => (OutputMode)mode;
    internal bool ShowingStill => Volatile.Read(ref showingStill);

    internal StreamWindow(int clientW, int clientH, Action<string> log)
    {
        this.log = log;
        wantW = Math.Max(160, clientW);
        wantH = Math.Max(90, clientH);
        thread = new Thread(Run) { IsBackground = true, Name = "SmokescreenStreamWindow" };
        thread.Start();
        if (!ready.Wait(5000)) StartError ??= "window thread does not respond";
    }

    /// <summary>Weg wechseln. Bei Still wird sofort neu gemalt.</summary>
    internal void SetMode(OutputMode m)
    {
        int old = Interlocked.Exchange(ref mode, (int)m);
        if (m == OutputMode.Still) { Interlocked.Exchange(ref lastFrameTick, 0); Post(WM_APP_REPAINT); }
        else if (old != (int)m) Post(WM_APP_REPAINT);
    }

    internal const string PausedText = "Stream paused", WaitText = "One moment";
    private volatile bool paused;

    /// <summary>Welcher Text auf dem Standbild steht. Ohne Pause ist es nur eine Lücke, kein "paused".</summary>
    internal void SetPaused(bool on)
    {
        if (paused == on) return;
        paused = on;
        Post(WM_APP_REPAINT);
    }

    /// <summary>Vom Render-Thread nach erfolgreichem Present (Grafikkarte).</summary>
    internal void MarkFrame() => Interlocked.Exchange(ref lastFrameTick, Environment.TickCount64);

    /// <summary>Vom Render-Thread, falls ein Bild nach dem Wechsel auf Standbild noch durchkam.</summary>
    internal void RequestRepaint() => Post(WM_APP_REPAINT);

    /// <summary>Hauptspeicher-Weg: BGRA-Zeilen von unten nach oben. Gibt einen freien Puffer zurück.</summary>
    internal byte[] SubmitMemoryFrame(byte[] pixels, int w, int h)
    {
        byte[] spare;
        lock (gate)
        {
            spare = memSpare;
            memSpare = memPixels;
            memPixels = pixels;
            memW = w;
            memH = h;
        }
        Interlocked.Exchange(ref lastFrameTick, Environment.TickCount64);
        Post(WM_APP_REPAINT);
        return spare;
    }

    internal void RequestClientSize(int w, int h)
    {
        Volatile.Write(ref wantW, w);
        Volatile.Write(ref wantH, h);
        Post(WM_APP_SIZE);
    }

    internal void Close(int waitMs)
    {
        closing = true;
        Post(WM_APP_CLOSE);
        if (Thread.CurrentThread != thread) thread.Join(waitMs);
    }

    /// <summary>Für <paramref name="ms"/> Millisekunden vor das Spiel holen (ohne Fokus), danach wieder dahinter.</summary>
    internal void ShowBriefly(int ms)
    {
        var h = hwnd;
        if (h != IntPtr.Zero) Win32.PostMessageW(h, WM_APP_SHOW, (IntPtr)Math.Clamp(ms, 500, 60000), IntPtr.Zero);
    }

    private void Post(uint msg)
    {
        var h = hwnd;
        if (h != IntPtr.Zero) Win32.PostMessageW(h, msg, IntPtr.Zero, IntPtr.Zero);
    }

    private void Run()
    {
        try
        {
            active = this;
            IntPtr inst = Win32.GetModuleHandleW(IntPtr.Zero);
            fixed (char* cls = ClassName)
            {
                var wc = new Win32.WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(Win32.WNDCLASSEXW),
                    style = 0x0003, // CS_HREDRAW | CS_VREDRAW
                    lpfnWndProc = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&WndProc,
                    hInstance = inst,
                    hCursor = Win32.LoadCursorW(IntPtr.Zero, (IntPtr)32512),
                    lpszClassName = (IntPtr)cls,
                };
                if (Win32.RegisterClassExW(ref wc) == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != Win32.ERROR_CLASS_ALREADY_EXISTS) throw new InvalidOperationException($"RegisterClassExW error {err}");
                }
            }
            stillBrush = Win32.CreateSolidBrush(Win32.Rgb(0x20, 0x24, 0x28));
            IntPtr game = FindGameWindow();
            var at = new Win32.POINT();
            if (game != IntPtr.Zero && Win32.IsIconic(game) == 0) Win32.ClientToScreen(game, ref at);
            IntPtr h = Win32.CreateWindowExW(ExStyle, ClassName, Title, Style, at.X, at.Y, wantW, wantH,
                IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            if (h == IntPtr.Zero) throw new InvalidOperationException($"CreateWindowExW error {Marshal.GetLastWin32Error()}");
            hwnd = h;
            // Ohne diesen Aufruf bleibt ein Layered-Fenster unsichtbar
            if (Win32.SetLayeredWindowAttributes(h, 0, 255, Win32.LWA_ALPHA) == 0)
                throw new InvalidOperationException($"SetLayeredWindowAttributes error {Marshal.GetLastWin32Error()}");
            // So groß wie der Bildschirm hielte Windows es sonst für ein Vollbildprogramm und nähme die Taskleiste weg
            Win32.SetPropW(h, "NonRudeHWND", (IntPtr)1);
            PlaceBehind(game);
            Win32.ShowWindow(h, Win32.SW_SHOWNOACTIVATE);
            PlaceBehind(game);
            if (Win32.SetTimer(h, (IntPtr)TimerWatchdog, 200, IntPtr.Zero) == IntPtr.Zero) log("stream window: SetTimer failed, still image watchdog missing");
            log($"stream window created: HWND=0x{h.ToInt64():X}, client {wantW}x{wantH}, behind game window 0x{game.ToInt64():X}");
            ready.Set();
            while (Win32.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                Win32.TranslateMessage(ref msg);
                Win32.DispatchMessageW(ref msg);
            }
        }
        catch (Exception e)
        {
            StartError = e.Message;
            log("stream window: " + e.Message);
        }
        finally
        {
            var h = hwnd;
            hwnd = IntPtr.Zero;
            if (h != IntPtr.Zero && Win32.IsWindow(h) != 0) Win32.DestroyWindow(h);
            if (stillBrush != IntPtr.Zero) Win32.DeleteObject(stillBrush);
            stillBrush = IntPtr.Zero;
            if (ReferenceEquals(active, this)) active = null;
            ready.Set();
        }
    }

    // Direkt hinter das Spiel. Ist das Spiel "topmost" (exklusives Vollbild), ganz nach hinten, damit das
    // eigene Fenster nicht selbst topmost wird.
    private void PlaceBehind(IntPtr game)
    {
        IntPtr after = Win32.HWND_BOTTOM;
        if (game != IntPtr.Zero && (Win32.GetWindowLong(game, Win32.GWL_EXSTYLE) & (int)Win32.WS_EX_TOPMOST) == 0) after = game;
        if (Win32.SetWindowPos(hwnd, after, 0, 0, 0, 0, Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER | Win32.SWP_NOMOVE | Win32.SWP_NOSIZE) == 0)
            log($"stream window: SetWindowPos error {Marshal.GetLastWin32Error()}");
    }

    // Folgt der Bildfläche des Spiels (verschoben, anderer Bildschirm, Vollbild an oder aus). Ist das Spiel minimiert,
    // liegt das Stream-Fenster ganz hinten statt über den anderen Fenstern; danach wieder hinter dem Spiel.
    private void FollowGame(IntPtr h)
    {
        if (placedByUser) return;
        IntPtr game = FindGameWindow();
        if (game == IntPtr.Zero) return;
        bool minimized = Win32.IsIconic(game) != 0;
        if (minimized != gameMinimized)
        {
            gameMinimized = minimized;
            PlaceBehind(minimized ? IntPtr.Zero : game);
        }
        var to = new Win32.POINT();
        if (minimized || Win32.ClientToScreen(game, ref to) == 0 || Win32.GetWindowRect(h, out var r) == 0 || r.Left == to.X && r.Top == to.Y) return;
        Win32.SetWindowPos(h, IntPtr.Zero, to.X, to.Y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }

    /// <summary>Resolution of the screen the game is on, 0x0 if unknown.</summary>
    internal static (int W, int H) GameScreen()
    {
        IntPtr game = FindGameWindow();
        var info = new Win32.MONITORINFO { cbSize = sizeof(Win32.MONITORINFO) };
        if (game == IntPtr.Zero || Win32.GetMonitorInfoW(Win32.MonitorFromWindow(game, 2 /* nächster */), ref info) == 0) return (0, 0);
        return (info.rcMonitor.Right - info.rcMonitor.Left, info.rcMonitor.Bottom - info.rcMonitor.Top);
    }

    internal static IntPtr FindGameWindow()
    {
        foundGame = IntPtr.Zero;
        Win32.EnumWindows((IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)&EnumProc, IntPtr.Zero);
        return foundGame;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int EnumProc(IntPtr h, IntPtr param)
    {
        try
        {
            Win32.GetWindowThreadProcessId(h, out uint pid);
            if (pid != Win32.GetCurrentProcessId()) return 1;
            char* name = stackalloc char[64];
            int n = Win32.GetClassNameW(h, name, 64);
            if (n > 0 && new string(name, 0, n) == "UnityWndClass") { foundGame = h; return 0; }
        }
        catch { }
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        try
        {
            var self = active;
            if (self != null && (self.hwnd == h || self.hwnd == IntPtr.Zero)) return self.OnMessage(h, msg, w, l);
        }
        catch { }
        return Win32.DefWindowProcW(h, msg, w, l);
    }

    private IntPtr OnMessage(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        switch (msg)
        {
            case Win32.WM_MOUSEACTIVATE: return (IntPtr)Win32.MA_NOACTIVATE;
            case Win32.WM_ERASEBKGND: return (IntPtr)1;
            case Win32.WM_NCHITTEST: return (IntPtr)Win32.HTCAPTION; // kein Rahmen: überall mit der Maus zu ziehen
            case Win32.WM_MOVING: placedByUser = true; break;
            case Win32.WM_PAINT: Paint(h); return IntPtr.Zero;
            case Win32.WM_SYSCOMMAND:
                if (((int)w & 0xFFF0) == 0xF020) return IntPtr.Zero; // SC_MINIMIZE: OBS listet minimierte Fenster nicht
                break;
            case Win32.WM_CLOSE:
                if (!closing) return IntPtr.Zero; // der Nutzer schließt das Stream-Fenster nicht versehentlich
                Win32.DestroyWindow(h);
                return IntPtr.Zero;
            case WM_APP_CLOSE:
                Win32.DestroyWindow(h);
                return IntPtr.Zero;
            case Win32.WM_DESTROY:
                hwnd = IntPtr.Zero;
                Win32.PostQuitMessage(0);
                return IntPtr.Zero;
            case Win32.WM_EXITSIZEMOVE:
                FitClient(h);
                break;
            case Win32.WM_GETMINMAXINFO:
                {
                    var mm = (Win32.MINMAXINFO*)l;
                    mm->maxTrackSize.X = Math.Max(mm->maxTrackSize.X, 8192);
                    mm->maxTrackSize.Y = Math.Max(mm->maxTrackSize.Y, 8192);
                    return IntPtr.Zero;
                }
            case WM_APP_SIZE:
                FollowGame(h);
                FitClient(h);
                return IntPtr.Zero;
            case WM_APP_REPAINT:
                Win32.InvalidateRect(h, IntPtr.Zero, 0);
                return IntPtr.Zero;
            case WM_APP_SHOW:
                placedByUser = false; // der Knopf holt ein weggezogenes Fenster auch wieder zum Spiel zurück
                FollowGame(h);
                Win32.SetWindowPos(h, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
                Win32.SetTimer(h, (IntPtr)TimerShow, (uint)w, IntPtr.Zero);
                return IntPtr.Zero;
            case Win32.WM_TIMER:
                if ((int)w == TimerShow)
                {
                    Win32.KillTimer(h, (IntPtr)TimerShow);
                    PlaceBehind(FindGameWindow());
                    return IntPtr.Zero;
                }
                Watchdog(h);
                return IntPtr.Zero;
        }
        return Win32.DefWindowProcW(h, msg, w, l);
    }

    private bool Fresh() =>
        mode != (int)OutputMode.Still && Environment.TickCount64 - Interlocked.Read(ref lastFrameTick) < StaleMs;

    // Fenster auf die Spielauflösung bringen, falls es abweicht (Größenänderung durch Windows, etwa nach einem
    // Monitor- oder DPI-Wechsel).
    private void FitClient(IntPtr h)
    {
        int w = Volatile.Read(ref wantW), ht = Volatile.Read(ref wantH);
        if (Win32.GetClientRect(h, out var rc) != 0 && rc.Right == w && rc.Bottom == ht) return;
        if (w == refusedW && ht == refusedH) return; // Windows hat diese Größe schon einmal abgelehnt
        Win32.SetWindowPos(h, IntPtr.Zero, 0, 0, w, ht, Win32.SWP_NOMOVE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        if (Win32.GetClientRect(h, out rc) != 0 && (rc.Right != w || rc.Bottom != ht))
        {
            refusedW = w; refusedH = ht;
            log($"stream window: size {w}x{ht} refused by Windows, got {rc.Right}x{rc.Bottom} (frame is scaled)");
        }
        else refusedW = refusedH = 0;
    }
    private int refusedW, refusedH;

    private void Watchdog(IntPtr h)
    {
        FollowGame(h);
        FitClient(h);
        bool fresh = Fresh();
        if (!fresh && !showingStill) Win32.InvalidateRect(h, IntPtr.Zero, 0);
        if (fresh && showingStill && mode == (int)OutputMode.Gpu) Volatile.Write(ref showingStill, false);
    }

    private void Paint(IntPtr h)
    {
        var dc = Win32.BeginPaint(h, out var ps);
        try
        {
            if (dc == IntPtr.Zero) return;
            Win32.GetClientRect(h, out var rc);
            bool fresh = Fresh();
            if (fresh && mode == (int)OutputMode.Gpu)
            {
                // Inhalt kommt vom Render-Thread. Nichts malen; nach einer Größenänderung ist die neue Fläche
                // bis zum nächsten Bild leer (schwarz), nie ein fremdes Bild.
                Volatile.Write(ref showingStill, false);
                return;
            }
            if (fresh && mode == (int)OutputMode.Memory && DrawMemory(dc, rc)) { Volatile.Write(ref showingStill, false); return; }
            DrawStill(dc, rc);
            Volatile.Write(ref showingStill, true);
        }
        finally { Win32.EndPaint(h, ref ps); }
    }

    private bool DrawMemory(IntPtr dc, Win32.RECT rc)
    {
        lock (gate)
        {
            if (memPixels == null || memW <= 0 || memH <= 0 || memPixels.Length < memW * memH * 4) return false;
            var bi = new Win32.BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(Win32.BITMAPINFOHEADER), biWidth = memW, biHeight = memH, // positiv: unten zuerst
                biPlanes = 1, biBitCount = 32, biCompression = 0,
            };
            Win32.SetStretchBltMode(dc, 4); // HALFTONE
            Win32.SetBrushOrgEx(dc, 0, 0, IntPtr.Zero);
            fixed (byte* p = memPixels)
            {
                int lines = Win32.StretchDIBits(dc, 0, 0, rc.Right, rc.Bottom, 0, 0, memW, memH, p, &bi, 0, 0x00CC0020);
                return lines > 0;
            }
        }
    }

    private void DrawStill(IntPtr dc, Win32.RECT rc)
    {
        Win32.FillRect(dc, ref rc, stillBrush);
        int size = Math.Max(14, (rc.Bottom - rc.Top) / 14);
        IntPtr font = Win32.CreateFontW(-size, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        IntPtr old = font != IntPtr.Zero ? Win32.SelectObject(dc, font) : IntPtr.Zero;
        Win32.SetBkMode(dc, 1);
        Win32.SetTextColor(dc, Win32.Rgb(0x9A, 0xA3, 0xAD));
        Win32.DrawTextW(dc, paused ? PausedText : WaitText, -1, ref rc, 0x1 | 0x4 | 0x20);
        if (font != IntPtr.Zero) { Win32.SelectObject(dc, old); Win32.DeleteObject(font); }
    }
}
