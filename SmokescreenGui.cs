// Unknown's Smokescreen - Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Einstellungsmenü (F3) und Zustandsanzeige, beide als IMGUI im Spielfenster.
// Warum IMGUI: Die öffentliche Fassung zeichnet im Durchgang "mask" nur die Kameras des Spiels nach, IMGUI
// gehört nicht dazu und erscheint dort nie. Im Durchgang "copy" (Hauptmenü, Lobby, Endbildschirm) wird dagegen
// das fertige Spielbild übernommen, und darin steckt alles, was in diesem Bild per IMGUI gezeichnet wurde.
// Deshalb:
//   - die Zustandsanzeige erscheint nur, solange die öffentliche Fassung im Durchgang "mask" entsteht,
//   - in jedem Bild, in dem hier etwas gezeichnet wurde, merkt sich der Controller das (GuiDrawnFrame) und
//     schickt bei "copy" das Standbild statt des Bildes.
// Die Komponente ist abgeschaltet (kein OnGUI, keine Kosten), solange weder Menü noch Anzeige sichtbar sind.
using System;
using System.Globalization;
using UnityEngine;
using UnknownsSmokescreen.Masking;

namespace UnknownsSmokescreen;

public class SmokescreenGui : MonoBehaviour
{
    public SmokescreenGui(IntPtr ptr) : base(ptr) { }

    private static SmokescreenGui instance;

    /// <summary>Settings menu is open.</summary>
    public static bool Open { get; private set; }

    private static GUIStyle label, small, button, title, status, box;
    private static Texture2D panel;
    private static float styleScale = -1;
    private static Rect menuRect;
    private static int menuOpenedFrame;

    private void Awake()
    {
        instance = this;
        useGUILayout = false;
        enabled = false;
    }

    public static void Toggle() { if (Open) Close(); else Show(); }

    public static void Show()
    {
        Open = true;
        menuOpenedFrame = Time.frameCount;
        UpdateEnabled();
    }

    public static void Close()
    {
        Open = false;
        UpdateEnabled();
    }

    /// <summary>true while the player types into the chat: the mod's keys are ignored then.</summary>
    internal static bool TakesKeys()
    {
        try
        {
            // _instance, not Instance: outside a game the getter builds an empty HudManager whose Update throws every frame
            var hud = HudManager._instance;
            return !ReferenceEquals(hud, null) && hud.m_CachedPtr != IntPtr.Zero && hud.Chat != null && hud.Chat.IsOpenOrOpening;
        }
        catch { return false; }
    }

    /// <summary>Status line is wanted in this frame (only in the real game window, only while the public view is
    /// drawn as "mask", see the file header). Not while "mask" is only there to leave patch notes out: the main menu
    /// keeps looking as usual.</summary>
    private static bool StatusWanted =>
        StreamController.Active && SmokescreenPlugin.StatusOverlay.Value && StreamController.LastMode == "mask"
        && !UnknownsSmokescreen.Masking.PatchNotes.Open;

    /// <summary>Windows 7 without desktop composition (Basic theme): a covered window has no surface of its own, so a
    /// window capture of the stream window reads the screen above it, which is the real game. The mod cannot prevent
    /// that. The streamer gets a warning in the game window that cannot be switched off, in every scene.</summary>
    private static bool CompositionWarning
    {
        get
        {
            var o = StreamController.Output;
            return StreamController.Active && o != null && o.CompositionOff;
        }
    }

    internal static void UpdateEnabled()
    {
        var i = instance;
        if (ReferenceEquals(i, null) || i.m_CachedPtr == IntPtr.Zero) return;
        bool want = Open || StatusWanted || CompositionWarning;
        i.SetEnabled(want);
    }

    // ---- Texte --------------------------------------------------------------------------------------------------

    /// <summary>Short state for the status line: live, paused, fallback, still image (reason), off.</summary>
    public static string StateText()
    {
        if (!StreamController.Active) return "off";
        if (StreamController.Paused) return "paused";
        var o = StreamController.Output;
        if (o == null) return "still image (no stream window)";
        if (StreamController.LastStillReason != null) return "still image (" + StreamController.LastStillReason + ")";
        switch (o.PathKey)
        {
            case "gpu": return o.ShowingStill ? "still image (waiting for frame)" : "live";
            case "memory": return o.ShowingStill ? "still image (waiting for frame)" : "fallback";
            default: return "still image (" + (o.Reason ?? "unknown") + ")";
        }
    }

    /// <summary>Output path for the menu: GPU, memory, still image with reason.</summary>
    public static string PathText()
    {
        var o = StreamController.Output;
        if (!StreamController.Active || o == null) return "none (stream window off)";
        switch (o.PathKey)
        {
            case "gpu": return "GPU";
            case "memory": return "memory (fallback)";
            default: return "still image (" + (o.Reason ?? "unknown") + ")";
        }
    }

    private static string ActivationText()
    {
        string streamer = StreamController.StreamerModeOn ? "on" : "off";
        return SmokescreenPlugin.Activation.Value switch
        {
            ActivationMode.StreamerMode => $"Activation: with Streamer Mode (Streamer Mode is {streamer})",
            ActivationMode.Always => "Activation: always",
            _ => "Activation: off",
        };
    }

    private static void NextActivation()
    {
        var a = SmokescreenPlugin.Activation;
        a.Value = a.Value switch
        {
            ActivationMode.StreamerMode => ActivationMode.Always,
            ActivationMode.Always => ActivationMode.Off,
            _ => ActivationMode.StreamerMode,
        };
        SmokescreenPlugin.Logger.LogInfo("Menu: Activation " + a.Value);
    }

    // ---- Zeichnen -----------------------------------------------------------------------------------------------

    private static void Styles()
    {
        float s = Mathf.Clamp(Screen.height / 1080f, 0.6f, 3f);
        if (label != null && Math.Abs(s - styleScale) < 0.01f && panel != null && panel.m_CachedPtr != IntPtr.Zero) return;
        styleScale = s;
        if (panel == null || panel.m_CachedPtr == IntPtr.Zero)
        {
            panel = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            panel.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f, 0.94f));
            panel.Apply();
        }
        // GUI.DrawTexture ist im Spiel weggekürzt ("Method unstripping failed"); die Fläche kommt deshalb als
        // Hintergrund einer GUI.Box.
        box = new GUIStyle(GUI.skin.box);
        box.normal.background = panel;
        label = new GUIStyle(GUI.skin.label) { fontSize = (int)(20 * s), wordWrap = false };
        label.normal.textColor = new Color(0.9f, 0.92f, 0.95f);
        small = new GUIStyle(label) { fontSize = (int)(16 * s) };
        small.normal.textColor = new Color(0.62f, 0.66f, 0.72f);
        title = new GUIStyle(label) { fontSize = (int)(26 * s), fontStyle = FontStyle.Bold };
        button = new GUIStyle(GUI.skin.button) { fontSize = (int)(20 * s), alignment = TextAnchor.MiddleLeft };
        button.padding.left = (int)(14 * s);
        status = new GUIStyle(label) { fontSize = (int)(15 * s) };
        status.normal.textColor = new Color(0.8f, 0.83f, 0.88f);
    }

    private void OnGUI()
    {
        try
        {
            var ev = Event.current;
            if (ev == null) return;
            Styles();
            bool drew = false;
            if (Open) { DrawMenu(ev); drew = true; }
            else
            {
                if (CompositionWarning) { DrawCompositionWarning(); drew = true; }
                if (StatusWanted) { DrawStatus(); drew = true; }
            }
            if (drew && ev.type == EventType.Repaint) StreamController.GuiDrawnFrame = Time.frameCount;
        }
        catch (Exception e)
        {
            SmokescreenPlugin.Logger.LogWarning("Menu: " + e.Message);
            Open = false;
            enabled = false;
        }
    }

    private static GUIStyle warning, warningBox;
    private static Texture2D warningPanel;

    private static void DrawCompositionWarning()
    {
        float s = styleScale;
        if (warningPanel == null || warningPanel.m_CachedPtr == IntPtr.Zero)
        {
            warningPanel = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            warningPanel.SetPixel(0, 0, new Color(0.75f, 0.08f, 0.08f, 0.92f));
            warningPanel.Apply();
            warning = null;
        }
        if (warning == null || warning.fontSize != (int)(20 * s))
        {
            warning = new GUIStyle(status) { fontSize = (int)(20 * s), fontStyle = FontStyle.Bold, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            warning.normal.textColor = Color.white;
            // GUI.DrawTexture is stripped in this game ("Method unstripping failed"): the red panel is the background of a GUI.Box.
            warningBox = new GUIStyle(GUI.skin.box);
            warningBox.normal.background = warningPanel;
        }
        var r = new Rect(Screen.width * 0.15f, 10 * s, Screen.width * 0.7f, 76 * s);
        GUI.Box(r, GUIContent.none, warningBox);
        GUI.Label(r, "Smokescreen: desktop composition (Aero) is off. A window capture can show the REAL game.\nTurn on an Aero theme, or keep the stream window uncovered.", warning);
    }

    private static void DrawStatus()
    {
        float s = styleScale;
        var r = new Rect(12 * s, Screen.height - 34 * s, 520 * s, 26 * s);
        GUI.Label(r, "Smokescreen: " + StateText(), status);
    }

    private static void DrawMenu(Event ev)
    {
        float s = styleScale;
        float w = 640 * s, row = 48 * s, pad = 22 * s;
        float h = pad * 2 + 44 * s + row * 7 + 34 * s;
        menuRect = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
        GUI.Box(menuRect, GUIContent.none, box);
        float x = menuRect.x + pad, y = menuRect.y + pad, bw = w - pad * 2;
        GUI.Label(new Rect(x, y, bw, 40 * s), $"{SmokescreenPlugin.Name} v{SmokescreenPlugin.Version}", title);
        y += 44 * s;

        // 1 Activation
        if (GUI.Button(new Rect(x, y, bw, row - 8 * s), ActivationText(), button)) NextActivation();
        y += row;
        // 2 Pause
        if (GUI.Button(new Rect(x, y, bw, row - 8 * s), $"Pause stream ({SmokescreenPlugin.PauseKey.Value}): {(StreamController.Paused ? "paused" : "no")}", button))
            StreamController.TogglePause();
        y += row;
        // 3 Status line
        if (GUI.Button(new Rect(x, y, bw, row - 8 * s), $"Status line in game window: {(SmokescreenPlugin.StatusOverlay.Value ? "on" : "off")}", button))
            SmokescreenPlugin.StatusOverlay.Value = !SmokescreenPlugin.StatusOverlay.Value;
        y += row;
        // 4 Private role sounds
        if (GUI.Button(new Rect(x, y, bw, row - 8 * s), $"Mute private role sounds while streaming: {(SmokescreenPlugin.MuteRoleSounds.Value ? "on" : "off")}", button))
            SmokescreenPlugin.MuteRoleSounds.Value = !SmokescreenPlugin.MuteRoleSounds.Value;
        y += row;
        // 5 Show stream window
        bool canShow = StreamController.Output != null;
        GUI.enabled = canShow;
        if (GUI.Button(new Rect(x, y, bw, row - 8 * s), "Show stream window (5 s, to pick it in OBS)", button)) StreamController.ShowStreamWindow();
        GUI.enabled = true;
        y += row;
        // 6 Output path, 7 mask cost (display only)
        GUI.Label(new Rect(x, y, bw, row), "Output: " + PathText(), label);
        y += row;
        string cost = StreamController.Active && !StreamController.Paused ? StreamController.MaskMilliseconds.ToString("0.00", CultureInfo.InvariantCulture) + " ms per frame" : "none";
        GUI.Label(new Rect(x, y, bw, row), "Public view cost: " + cost, label);
        y += row;
        GUI.Label(new Rect(x, y, bw, 30 * s), $"{SmokescreenPlugin.MenuKey.Value} or Esc closes this menu. OBS: capture the window \"Smokescreen Stream\".", small);
    }
}
