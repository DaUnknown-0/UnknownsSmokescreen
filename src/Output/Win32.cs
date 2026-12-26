// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// Nur Funktionen, die es seit Windows 2000/XP gibt (user32, gdi32). Alle Zeiger als IntPtr, damit die
// Strukturen in 32 und 64 Bit stimmen.
using System;
using System.Runtime.InteropServices;

namespace UnknownsSmokescreen.Output;

internal static unsafe class Win32
{
    internal const uint WS_POPUP = 0x80000000;
    internal const uint WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x00080000, WS_EX_TOPMOST = 0x00000008, LWA_ALPHA = 2;
    internal const uint WM_DESTROY = 0x0002, WM_SIZE = 0x0005, WM_PAINT = 0x000F, WM_CLOSE = 0x0010, WM_QUIT = 0x0012,
        WM_ERASEBKGND = 0x0014, WM_GETMINMAXINFO = 0x0024, WM_MOUSEACTIVATE = 0x0021, WM_TIMER = 0x0113,
        WM_SYSCOMMAND = 0x0112, WM_EXITSIZEMOVE = 0x0232, WM_NCHITTEST = 0x0084, WM_MOVING = 0x0216, WM_APP = 0x8000;
    internal const int HTCAPTION = 2, MA_NOACTIVATE = 3, SW_SHOWNOACTIVATE = 4, SW_MINIMIZE = 6, SW_RESTORE = 9;
    internal const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
    internal static readonly IntPtr HWND_BOTTOM = (IntPtr)1;
    internal const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    internal const int ERROR_CLASS_ALREADY_EXISTS = 1410;

    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)] internal struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; public uint priv; }
    [StructLayout(LayoutKind.Sequential)] internal struct PAINTSTRUCT { public IntPtr hdc; public int fErase; public RECT rcPaint; public int fRestore, fIncUpdate; public fixed byte reserved[32]; }
    [StructLayout(LayoutKind.Sequential)] internal struct MINMAXINFO { public POINT reserved, maxSize, maxPosition, minTrackSize, maxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct WNDCLASSEXW
    {
        public uint cbSize, style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground, lpszMenuName, lpszClassName, hIconSm;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [DllImport("kernel32.dll")] internal static extern IntPtr GetModuleHandleW(IntPtr name);
    [DllImport("kernel32.dll")] internal static extern uint GetCurrentProcessId();
    [DllImport("user32.dll", SetLastError = true)] internal static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] internal static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] internal static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] internal static extern int TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] internal static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] internal static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] internal static extern int PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] internal static extern int DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern int IsWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern int IsIconic(IntPtr h);
    [DllImport("user32.dll")] internal static extern int ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", SetLastError = true)] internal static extern int SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] internal static extern int GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] internal static extern int GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] internal static extern int ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll", SetLastError = true)] internal static extern int SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int SetPropW(IntPtr h, string name, IntPtr value);
    [DllImport("user32.dll")] internal static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] internal static extern int KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32.dll")] internal static extern int InvalidateRect(IntPtr h, IntPtr rect, int erase);
    [DllImport("user32.dll")] internal static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] internal static extern int EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] internal static extern IntPtr LoadCursorW(IntPtr inst, IntPtr name);
    [DllImport("user32.dll")] internal static extern int FillRect(IntPtr hdc, ref RECT r, IntPtr brush);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int DrawTextW(IntPtr hdc, string text, int len, ref RECT r, uint format);
    [DllImport("user32.dll")] internal static extern int GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] internal static extern int EnumWindows(IntPtr proc, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassNameW(IntPtr h, char* name, int max);
    [DllImport("user32.dll")] internal static extern int IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] internal static extern int GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(IntPtr h, int index);

    [DllImport("user32.dll")] internal static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] internal static extern int BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] internal static extern int StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] internal static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] internal static extern int DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] internal static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] internal static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike,
        uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll")] internal static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] internal static extern int SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")]
    internal static extern int StretchDIBits(IntPtr hdc, int xd, int yd, int wd, int hd, int xs, int ys, int ws, int hs,
        void* bits, BITMAPINFOHEADER* info, uint usage, uint rop);

    internal static uint Rgb(int r, int g, int b) => (uint)(r | (g << 8) | (b << 16));
    internal static IntPtr MakeLParam(int lo, int hi) => (IntPtr)((hi << 16) | (lo & 0xFFFF));
}
