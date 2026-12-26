// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Ablauf je Bild (WaitForEndOfFrame, also nachdem Unity das echte Bild fertig gezeichnet hat und bevor es
// angezeigt wird):
//   1. Lage bestimmen: außerhalb einer Runde (Hauptmenü, Lobby, Endbildschirm) wird das fertige Spielbild
//      unverändert übernommen ("copy"), außer es steht etwas Nicht-Öffentliches darauf (angemeldete Renderer,
//      Patchnotes von Host Tools). Dann und in jeder anderen Lage läuft der öffentliche Durchgang ("mask").
//   2. Öffentlicher Durchgang: die Regeln (Rules.cs) schalten über PassState Renderer ab und Zwillinge an,
//      dann zeichnet eine eigene, sonst abgeschaltete Kamera jede Bildschirmkamera des Spiels in
//      PublicFrame.Texture nach. Danach stellt PassState.Restore() in einem finally alles zurück.
//   3. Jede Ausnahme macht das Bild ungültig; die Ausgabe zeigt dann ihr Standbild.
// Das echte Bild ist zu diesem Zeitpunkt schon gezeichnet. Weil Umschalten, Zeichnen und Zurückstellen ohne
// Unterbrechung im Hauptthread nacheinander laufen, sehen weder Spiel-Logik noch das nächste echte Bild einen
// geänderten Wert.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

public class MaskRunner : MonoBehaviour
{
    public MaskRunner(IntPtr ptr) : base(ptr) { }

    internal static MaskRunner Instance;
    private Camera proxy;
    private Il2CppReferenceArray<Camera> cameras = new(16);
    private readonly Camera[] screen = new Camera[16];
    private readonly float[] depths = new float[16];
    private RenderTexture flipTemp;
    private int lastScene = int.MinValue;
    private int blockedFrames = 2;
    private static int frame;
    internal static int Frame => frame;
    /// <summary>Der öffentliche Durchgang läuft in Menü oder Lobby nur, weil das Einstellungsmenü offen ist.</summary>
    internal static bool OnlyForMenu;

#pragma warning disable CS0649 // setzt nur das Prüfwerkzeug, per Reflection
    /// <summary>Nur für Tests: läuft im selben Bildende direkt vor bzw. nach dem öffentlichen Durchgang.</summary>
    internal static Action TestBeforePass, TestAfterPass;
    internal static bool SkipRules;
#pragma warning restore CS0649

    private void Awake() => Instance = this;
    private void Start() => StartCoroutine(Loop().WrapToIl2Cpp());

    [HideFromIl2Cpp]
    private IEnumerator Loop()
    {
        var end = new WaitForEndOfFrame();
        while (true)
        {
            yield return end;
            long t0 = Stopwatch.GetTimestamp();
            try { Step(); }
            catch (MaskGapException g)
            {
                Invalidate("lücke: " + g.Message);
                MaskLog.Warn("Bild ungültig, Regel ohne Ziel: " + g.Message);
            }
            catch (Exception e)
            {
                Invalidate("fehler: " + e.GetType().Name);
                MaskLog.Warn("Bildende: " + e);
            }
            PublicFrame.LastCpuMilliseconds = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            PublicFrame.Raise();
        }
    }

    private static void Invalidate(string why)
    {
        PublicFrame.Valid = false;
        PublicFrame.State = why;
    }

    private void Step()
    {
        frame++;
        PublicFrame.Number++;
        if (frame == 1) SelfCheck.Run();
        Trees.NextFrame(frame);
        if (!PublicFrame.Enabled)
        {
            Invalidate("aus");
            // Länger aus (Stream-Fenster zu, nicht nur kurz pausiert): die bildschirmgroßen Texturen freigeben.
            if (PublicFrame.Texture is not null || flipTemp is not null)
            {
                long now = Environment.TickCount64;
                if (offSince == 0) offSince = now;
                else if (now - offSince > 30000) ReleaseTargets();
            }
            return;
        }
        offSince = 0;

        int scene = Engine.SceneHandle;
        if (scene != lastScene)
        {
            lastScene = scene;
            blockedFrames = 2;
            Twins.Clear();
            Trees.Clear();
            CameraScreens.Clear();
            Lage.SceneChanged();
            Rules.SceneChanged();
        }
        if (blockedFrames > 0) { blockedFrames--; Invalidate("szenenwechsel"); return; }

        int w = Screen.width, h = Screen.height;
        if (w <= 0 || h <= 0) { Invalidate("kein bild"); return; }
        var rt = Target(w, h);
        if (rt == null) { Invalidate("keine textur"); return; }

        bool safe = Lage.IsSafeToCopy();
        Lage.InRound = !safe;
        bool patchNotes = PatchNotes.Scan(safe);
        // Offenes Einstellungsmenü dieser Mod: es ist Teil des fertigen Spielbilds. Der öffentliche Durchgang zeichnet es
        // nicht, der Stream läuft also weiter, und die Vorschau im Menü zeigt etwas.
        PrivateRegistry.Watch();
        bool copy = safe && !patchNotes && !PrivateRegistry.AnyDrawn();
        OnlyForMenu = copy && SmokescreenGui.Open;
        if (copy && !OnlyForMenu)
        {
            Copy(rt);
            PublicFrame.Mode = "copy";
            PublicFrame.Valid = true;
            PublicFrame.State = OkState();
            return;
        }

        // In einer Runde braucht die Übernahme ihre Zwischentextur nicht; in Menü und Lobby entsteht sie neu.
        if (!safe && flipTemp is not null) ReleaseFlip();

        PublicFrame.Valid = false;
        if (TestBeforePass != null) try { TestBeforePass(); } catch (Exception e) { MaskLog.Warn("Test vorher: " + e.Message); }
        try
        {
            if (!SkipRules) Rules.Collect(frame);
            RenderStack(rt);
            PublicFrame.Mode = "mask";
            PublicFrame.Valid = true;
            PublicFrame.State = OkState();
        }
        finally
        {
            PassState.Restore();
        }
        if (TestAfterPass != null) try { TestAfterPass(); } catch (Exception e) { MaskLog.Warn("Test nachher: " + e.Message); }
        if ((frame & 255) == 0) Twins.Sweep(frame);
    }

    private static string okName, okState;

    private static string OkState()
    {
        if (!ReferenceEquals(okName, Lage.Name)) { okName = Lage.Name; okState = "ok " + okName; }
        return okState;
    }

    // ---- Zieltextur ------------------------------------------------------------------------------------------

    private long offSince;

    private void ReleaseTargets()
    {
        var rt = PublicFrame.Texture;
        PublicFrame.Texture = null;
        if (PassState.Alive(rt)) { rt.Release(); Destroy(rt); }
        ReleaseFlip();
        offSince = 0;
    }

    private void ReleaseFlip()
    {
        if (PassState.Alive(flipTemp)) { flipTemp.Release(); Destroy(flipTemp); }
        flipTemp = null;
    }

    // Maße der Zieltextur, wie sie angelegt wurde (nur Target legt sie an)
    private static int targetW, targetH, targetAa;

    private static RenderTexture Target(int w, int h)
    {
        // Kantenglättung wie im Spiel, damit das nachgezeichnete Bild (mask) so scharf ist wie das echte.
        int aa = QualitySettings.antiAliasing;
        if (aa is not (2 or 4 or 8)) aa = 1;
        var rt = PublicFrame.Texture;
        if (PassState.Alive(rt) && targetW == w && targetH == h && targetAa == aa && rt.IsCreated()) return rt;
        if (PassState.Alive(rt)) { rt.Release(); Destroy(rt); }
        rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32)
        {
            name = "SmokescreenPublicFrame",
            hideFlags = HideFlags.HideAndDontSave,
            antiAliasing = aa,
        };
        if (!rt.Create()) { MaskLog.Warn($"RenderTexture {w}x{h} ließ sich nicht anlegen"); return null; }
        PublicFrame.Texture = rt;
        targetW = w; targetH = h; targetAa = aa;
        MaskLog.Info($"Zieltextur {w}x{h}, MSAA {aa}");
        return rt;
    }

    // ---- copy: fertiges Spielbild übernehmen -------------------------------------------------------------------

    private static bool? flipNeeded;
    private int flipW, flipH;

    private void Copy(RenderTexture rt)
    {
        // Auf Direct3D liegt das Ergebnis von CaptureScreenshotIntoRenderTexture auf dem Kopf.
        flipNeeded ??= SystemInfo.graphicsUVStartsAtTop;
        if (flipNeeded == false && targetAa <= 1) { ScreenCapture.CaptureScreenshotIntoRenderTexture(rt); return; }
        if (!PassState.Alive(flipTemp) || flipW != targetW || flipH != targetH)
        {
            ReleaseFlip();
            flipW = targetW; flipH = targetH;
            flipTemp = new RenderTexture(flipW, flipH, 0, RenderTextureFormat.ARGB32) { name = "SmokescreenCopyTemp", hideFlags = HideFlags.HideAndDontSave };
            flipTemp.Create();
        }
        ScreenCapture.CaptureScreenshotIntoRenderTexture(flipTemp);
        if (flipNeeded == true) Graphics.Blit(flipTemp, rt, new Vector2(1f, -1f), new Vector2(0f, 1f));
        else Graphics.Blit(flipTemp, rt);
    }

    // ---- mask: Kamerastapel nachzeichnen ----------------------------------------------------------------------

    private Camera Proxy()
    {
        if (PassState.Alive(proxy)) return proxy;
        var go = new GameObject("SmokescreenPublicCamera");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        proxy = go.AddComponent<Camera>();
        proxy.enabled = false;
        return proxy;
    }

    // Kameras anderer Mods, die für alle dasselbe zeigen (Vorspannfilme). Jede andere zusätzliche Bildschirmkamera
    // fehlt öffentlich: sie könnte das fertige echte Bild zeigen (so legt Colorblind sein Graubild über das Spiel).
    private static readonly HashSet<string> publicCameras = new() { "Atlas_CinematicCamera", "UTS_IntroFilmCamera" };
    private static readonly HashSet<string> reported = new();
    private static IntPtr mainCam;
    /// <summary>Für Testläufe: gezeichnete Kameras des letzten Durchgangs.</summary>
    internal static string LastStack = "";

    /// <summary>Die Kameras, aus denen das Spielbild entsteht: Spielkamera, HUD-Kamera und bekannte öffentliche Kameras
    /// mit demselben Ziel wie die Spielkamera. Lenkt eine Mod beide in eine eigene Textur um (Colorblind), zählt diese
    /// Textur als Bildschirm. Fehlt Spiel- oder HUD-Kamera, ist das Bild ungültig.</summary>
    internal int CollectScreenCameras()
    {
        var main = Camera.main;
        if (!PassState.Alive(main)) throw new InvalidOperationException("keine Spielkamera");
        mainCam = main.Pointer;
        IntPtr mainTarget = Native.Ptr(main.targetTexture), hud = IntPtr.Zero;
        var h = HudManager._instance;
        if (PassState.Alive(h) && h.IsInScene())
        {
            var ui = h.UICamera;
            if (!PassState.Alive(ui)) throw new InvalidOperationException("keine HUD-Kamera");
            if (ui.IsLive()) hud = ui.Pointer;      // abgeschaltet: auch das echte Bild zeigt dann kein HUD
        }
        int n = Camera.allCamerasCount;
        if (cameras.Length < n) cameras = new Il2CppReferenceArray<Camera>(n + 8);
        n = Camera.GetAllCameras(cameras);
        int count = 0;
        bool haveMain = false, haveHud = hud == IntPtr.Zero;
        var p = Proxy();
        for (int i = 0; i < n && count < screen.Length; i++)
        {
            var c = cameras[i];
            if (!PassState.Alive(c) || c.Pointer == p.Pointer) continue;
            IntPtr target = Native.Ptr(c.targetTexture);
            if (c.targetDisplay != 0) continue;
            bool isMain = c.Pointer == main.Pointer, isHud = c.Pointer == hud;
            if (!isMain && !isHud)
            {
                if (target != mainTarget && target != IntPtr.Zero) continue;
                string name = c.name;
                if (!publicCameras.Contains(name))
                {
                    if (reported.Add(name)) MaskLog.Info($"zusätzliche Bildschirmkamera '{name}' fehlt öffentlich.");
                    continue;
                }
            }
            else if (target != mainTarget) continue;
            haveMain |= isMain;
            haveHud |= isHud;
            // nach Tiefe sortiert einfügen
            float d = c.depth;
            int j = count++;
            while (j > 0 && depths[j - 1] > d) { screen[j] = screen[j - 1]; depths[j] = depths[j - 1]; j--; }
            screen[j] = c;
            depths[j] = d;
        }
        if (!haveMain) throw new InvalidOperationException("Spielkamera nicht im Stapel");
        if (!haveHud) throw new InvalidOperationException("HUD-Kamera nicht im Stapel");
        return count;
    }

    internal void RenderStack(RenderTexture rt)
    {
        int count = CollectScreenCameras();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(true, true, Color.black);
        RenderTexture.active = prev;
        CameraScreens.Render();
        VisionShadow.Render();
        var p = Proxy();
        if (TestAfterPass != null) LastStack = "";
        for (int i = 0; i < count; i++)
        {
            var c = screen[i];
            if (TestAfterPass != null) LastStack += (i > 0 ? ", " : "") + c.name;
            p.CopyFrom(c);
            if (NightfallRules.WorldMask is int mask && c.Pointer == mainCam) p.cullingMask = mask;
            p.targetTexture = rt;
            p.enabled = false;
            p.Render();
        }
        p.targetTexture = null;
        for (int i = 0; i < count; i++) screen[i] = null;
    }

    private void OnDestroy()
    {
        PassState.Restore();
        Twins.Clear();
        ReleaseTargets();
        Invalidate("beendet");
    }
}
