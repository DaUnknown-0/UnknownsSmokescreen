// Unknown's Smokescreen - Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Verbindet die beiden Bausteine: Am Ende jedes Bildes meldet die Maske (PublicFrame.Produced) die öffentliche
// Fassung, und der Controller reicht genau diese Textur an StreamOutput.Present weiter. In jedem anderen Fall
// (nicht gültig, pausiert, Menü im übernommenen Spielbild, Ausnahme, unbekannte Lage) geht PresentInvalid(grund)
// an die Ausgabe, die dann ihr Standbild zeigt. Es gibt keinen Weg, auf dem eine andere Textur als
// PublicFrame.Texture an Present geht.
//
// Nicht aktiv (Activation Off oder Streamer-Modus aus): kein Stream-Fenster, Maske aus.
using System;
using System.Diagnostics;
using UnityEngine;
using UnknownsSmokescreen.Masking;
using UnknownsSmokescreen.Output;

namespace UnknownsSmokescreen;

public class StreamController : MonoBehaviour
{
    public StreamController(IntPtr ptr) : base(ptr) { }

    public static StreamController Instance { get; private set; }

    /// <summary>The stream output while active, otherwise null.</summary>
    public static StreamOutput Output { get; private set; }

    /// <summary>Stream window and public view are running.</summary>
    public static bool Active { get; private set; }

    /// <summary>Pause key pressed: the stream window shows the still image.</summary>
    public static bool Paused { get; private set; }

    /// <summary>Game setting "Streamer Mode", polled a few times per second.</summary>
    public static bool StreamerModeOn { get; private set; }

    /// <summary>Reason of the last frame that did not reach the stream window, null if it did.</summary>
    public static string LastStillReason { get; private set; } = "starting";

    /// <summary>Smoothed CPU time of the public view per frame in milliseconds.</summary>
    public static double MaskMilliseconds { get; private set; }

    // Beim Szenenwechsel (Lobby, Runde, Endbildschirm) fehlen der Maske ein paar Bilder. Bis dahin bleibt das letzte
    // öffentliche Bild im Stream-Fenster stehen statt des Standbilds, höchstens so lange, wie es als frisch gilt.
    private static long sceneChangeAt = long.MinValue / 2, presentedAt = long.MinValue / 2;

    /// <summary>Frame in which this mod drew IMGUI into the game frame (menu or status line).</summary>
    internal static int GuiDrawnFrame = -1;

    /// <summary>Mode of the last public frame ("mask", "copy" or "none").</summary>
    internal static string LastMode = "none";

    private static bool hooked;
    private static int warnings;
    private float nextPoll;
    private long lastNumber = -1;
    private int stalledFrames;
    private float retryOutputAt;

    private void Awake()
    {
        Instance = this;
        if (!hooked) { hooked = true; PublicFrame.Produced += OnFrame; }
    }

    private void Update()
    {
        try
        {
            if (Time.unscaledTime >= nextPoll)
            {
                nextPoll = Time.unscaledTime + 0.25f;
                StreamerModeOn = ReadStreamerMode();
            }
            bool want = Wanted();
            if (want != Active) SetActive(want);
            else if (Active && Output == null && Time.unscaledTime >= retryOutputAt) CreateOutput();

            bool menu = Input.GetKeyDown(SmokescreenPlugin.MenuKey.Value), pause = Input.GetKeyDown(SmokescreenPlugin.PauseKey.Value),
                close = SmokescreenGui.Open && Input.GetKeyDown(KeyCode.Escape);
            if ((menu || pause || close) && !SmokescreenGui.TakesKeys())
            {
                if (menu) SmokescreenGui.Toggle();
                else if (close) SmokescreenGui.Close();
                if (pause) TogglePause();
            }

            // Watchdog: if the public view stops reporting frames, the stream window gets the still image now
            // instead of only after its own one-second timeout.
            if (Active && Output != null)
            {
                long n = PublicFrame.Number;
                if (n == lastNumber) { if (++stalledFrames == 10) Output.PresentInvalid("public view stalled"); }
                else { lastNumber = n; stalledFrames = 0; }
            }
            while (UnknownsSmokescreen.Obs.ObsSetup.TryDequeueLog(out var line)) SmokescreenPlugin.Logger.LogInfo(line);
            SmokescreenGui.UpdateEnabled();
            OptionsMenuButton.Layout();
        }
        catch (Exception e) { Warn("Update: " + e.Message); }
    }

    // ---- Activation ---------------------------------------------------------------------------------------------

    public static bool Wanted() => SmokescreenPlugin.Activation.Value switch
    {
        ActivationMode.Always => true,
        ActivationMode.StreamerMode => StreamerModeOn,
        _ => false,
    };

    private static bool ReadStreamerMode()
    {
        try { return AmongUs.Data.DataManager.Settings.Gameplay.StreamerMode; }
        catch { return false; }
    }

    private void SetActive(bool on)
    {
        Active = on;
        if (on)
        {
            PublicFrame.Enabled = !Paused;
            lastNumber = -1;
            stalledFrames = 0;
            CreateOutput();
            SmokescreenPlugin.Logger.LogInfo($"Stream window on (Activation {SmokescreenPlugin.Activation.Value}, Streamer Mode {(StreamerModeOn ? "on" : "off")}).");
        }
        else
        {
            PublicFrame.Enabled = false;
            var o = Output;
            Output = null;
            try { o?.Shutdown(); } catch (Exception e) { Warn("Shutdown: " + e.Message); }
            LastStillReason = "off";
            SmokescreenPlugin.Logger.LogInfo($"Stream window off (Activation {SmokescreenPlugin.Activation.Value}, Streamer Mode {(StreamerModeOn ? "on" : "off")}).");
        }
    }

    private void CreateOutput()
    {
        try
        {
            Output = new StreamOutput(s => SmokescreenPlugin.Logger.LogInfo(s), s => SmokescreenPlugin.Logger.LogWarning(s));
            // Every game frame goes into the stream window (no cap of its own): the stream runs at the same frame rate
            // as Among Us itself, whatever its VSync or frame limit is set to.
            Output.MaxFramesPerSecond = 0;
            Output.Paused = Paused;
            Output.PresentInvalid("starting");
        }
        catch (Exception e)
        {
            Output = null;
            retryOutputAt = Time.unscaledTime + 5f;
            Warn("Stream output could not start: " + e.Message);
        }
    }

    public static void TogglePause()
    {
        Paused = !Paused;
        if (Active) PublicFrame.Enabled = !Paused;
        if (Output != null)
        {
            Output.Paused = Paused;
            if (Paused) Output.PresentInvalid("paused");
        }
        SmokescreenPlugin.Logger.LogInfo(Paused ? "Stream paused." : "Stream resumed.");
    }

    public static void ShowStreamWindow() => Output?.ShowWindowBriefly(5000);

    // ---- Per frame (end of frame, called by the public view) ----------------------------------------------------

    private static void OnFrame(RenderTexture rt, bool valid)
    {
        LastMode = valid ? PublicFrame.Mode : "none";
        var o = Output;
        if (o == null || !Active) return;
        try
        {
            string why = Check(rt, valid);
            if (why == null)
            {
                o.Present(rt);
                presentedAt = Environment.TickCount64;
                Preview.Take(rt);
                if (PublicFrame.Mode == "mask") MaskMilliseconds = MaskMilliseconds * 0.95 + PublicFrame.LastCpuMilliseconds * 0.05;
            }
            else
            {
                if (HoldLast()) return;
                o.PresentInvalid(why);
            }
            LastStillReason = why;
        }
        catch (Exception e)
        {
            LastStillReason = "error";
            try { o.PresentInvalid("error: " + e.GetType().Name); } catch { }
            Warn("Frame: " + e);
        }
    }

    /// <summary>Lücke rund um einen Szenenwechsel: das letzte öffentliche Bild stehen lassen. Nie bei Pause.</summary>
    private static bool HoldLast()
    {
        long now = Environment.TickCount64;
        if (PublicFrame.State == "szenenwechsel") sceneChangeAt = now;
        return !Paused && !PublicFrame.Valid && now - sceneChangeAt < StreamWindow.StaleMs && now - presentedAt < StreamWindow.StaleMs;
    }

    /// <summary>null when <paramref name="rt"/> is the valid public view of this frame, otherwise the reason.</summary>
    private static string Check(RenderTexture rt, bool valid)
    {
        if (Paused) return "paused";
        if (!valid) return Translate(PublicFrame.State);
        var own = PublicFrame.Texture;
        if (ReferenceEquals(rt, null) || rt.m_CachedPtr == IntPtr.Zero || ReferenceEquals(own, null) || rt.Pointer != own.Pointer)
            return "no public frame";
        string mode = PublicFrame.Mode;
        if (mode == "copy")
        {
            // "copy" takes the finished game frame, which contains this mod's IMGUI drawn in the same frame.
            if (GuiDrawnFrame == Time.frameCount) return "settings menu open";
            return null;
        }
        return mode == "mask" ? null : "unknown frame";
    }

    /// <summary>Short English reason for the states of the public view.</summary>
    internal static string Translate(string state)
    {
        if (string.IsNullOrEmpty(state)) return "no public frame";
        if (state == "aus") return "public view off";
        if (state == "szenenwechsel") return "scene change";
        if (state == "kein bild") return "no game frame";
        if (state == "keine textur") return "no texture";
        if (state == "beendet") return "stopped";
        if (state == "start") return "starting";
        if (state.StartsWith("fehler", StringComparison.Ordinal)) return "error" + state.Substring(6);
        if (state.StartsWith("lücke", StringComparison.Ordinal)) return "rule target missing" + state.Substring(5);
        return "public view not ready";
    }

    private static void Warn(string s)
    {
        if (warnings++ < 50) SmokescreenPlugin.Logger.LogWarning(s);
    }

    private void OnDestroy()
    {
        try { Output?.Shutdown(); } catch { }
        Output = null;
        Active = false;
    }
}
