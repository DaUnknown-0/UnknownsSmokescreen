// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Anzeigen, die Mods direkt an das HUD hängen. Öffentlich bleibt nur, was bekannt ist: die eigenen Teile des Spiels
// (beim Start des HUD gemerkt, bevor eine Mod etwas anhängt), die Fenster des Spiels (Meeting, Karte, Rauswurf ...)
// und die unten genannten Anzeigen, die jeder Spieler gleich sieht. Alles andere fehlt im Stream und steht einmal im
// Log. So verrät auch eine Anzeige nichts, die es bei diesem Stand der Mod noch gar nicht gab.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class HudRules
{
    // Steht hier nur, was für jede Rolle gleich aussieht und gleich oft erscheint. Bewusst nicht dabei: die Karten und
    // Listen der Süßigkeiten und Plätzchen (sie nennen Impostoren einen anderen Text), "HalloweenModeLine" (im
    // Schlussduell je nach Seite anders), die Rollenhilfe von Unknown's Collection.
    private static readonly HashSet<string> open = new()
    {
        "Atlas_CrisisHud", "Atlas_Fireworks",                               // Restzeit einer Krise, Feuerwerk
        "ScaredyBanner", "OmenCard", "MidnightStrike",                      // Schrei, Omen, Mitternacht: Meldung an alle
        "Hollowmere_BreakoutHud", "DixiPeephole", "TreatHint", "CookieHint",
        "NightfallFlareCount", "UCHelpButton", "CandyRain", "LobbySpiral",
    };

    // Tötungsszenen der Mods: wie die des Spiels nur für das Opfer selbst (es ist dann schon tot).
    private static readonly HashSet<string> killScenes = new() { "UCKillOverlay", "HalloweenKill", "ColdCaseKill" };

    private static readonly HashSet<string> vanilla = new();
    private static readonly Dictionary<IntPtr, (Transform t, bool window)> windows = new();

    /// <summary>Vor HudManager.Start und damit vor jeder Mod: was jetzt am HUD hängt, gehört zum Spiel.</summary>
    internal static void HudStarts(HudManager hud) => vanilla.UnionWith(Children.NamesOf(hud.transform));

    internal static void SceneChanged() => windows.Clear();

    internal static void Apply(HudManager hud, bool localDead)
    {
        if (vanilla.Count == 0) SelfCheck.Gap("HudManager.Start");
        var kids = Children.Of(hud.transform);
        for (int c = 0; c < kids.Count; c++)
        {
            var child = kids[c];
            if (!PassState.Alive(child) || !child.IsOn()) continue;
            string n = kids.Name(c);
            if (vanilla.Contains(n) || open.Contains(n) || n.StartsWith("Smokescreen", StringComparison.Ordinal)) continue;
            if (killScenes.Contains(n) && localDead && !Rules.killOverlayByMe) continue;
            if (IsWindow(child) || TorAccess.IsSettingsList(child.gameObject)) continue;
            Rules.HideUnknown("HUD", n, child);
        }
    }

    /// <summary>Fenster, die das Spiel selbst erst später an das HUD hängt.</summary>
    private static bool IsWindow(Transform t)
    {
        if (windows.TryGetValue(t.Pointer, out var known)) return known.window;
        bool window = Has<MeetingHud>(t) || Has<ExileController>(t) || Has<IntroCutscene>(t) || Has<MapBehaviour>(t) || Has<Minigame>(t)
                      || Has<OptionsMenuBehaviour>(t) || Has<HideAndSeekTimerBar>(t) || Has<HideAndSeekDeathPopup>(t);
        windows[t.Pointer] = (t, window);
        return window;
    }

    private static bool Has<T>(Transform t) where T : Component => PassState.Alive(t.GetComponent<T>());
}

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Start))]
internal static class HudSeen
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(HudManager __instance)
    {
        try { HudRules.HudStarts(__instance); } catch (Exception e) { MaskLog.Warn("HUD-Start: " + e.Message); }
    }
}
