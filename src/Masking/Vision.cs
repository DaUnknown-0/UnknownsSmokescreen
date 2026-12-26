// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Sichtradius. Impostoren (und Rollen mit Impostor-Sicht, der Lighter, der Lawyer) sehen weiter als ein
// gewöhnlicher Crewmate, beim Lichtausfall besonders deutlich. Öffentlich gilt deshalb der Crew-Radius, wenn er
// kleiner ist als der echte (min(echt, crew)): mehr Dunkel ist immer sicher. Ist der Crew-Radius größer
// (Sonnenbrille), bleibt der echte; das zeigt höchstens den Modifier, nie Rolle oder Team.
//
// Taschenlampenkegel: In der Werwolf-Nacht (Unknown's Collection) trägt jeder Crewmate eine Taschenlampe mit eigenem
// Radius, der Wolf und die Impostoren nicht. Sonst hat nur der Lighter von TOR einen Kegel. Öffentlich gilt immer die
// Fassung des Crewmates.
using System;
using System.Reflection;
using HarmonyLib;
using TheOtherRoles;
using UnityEngine;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsSmokescreen.Masking;

internal static class Vision
{
    internal static float RealRadius, CrewRadius;
    internal static bool Needed;
    /// <summary>Eine andere Regel hat ein zusätzliches Licht des lokalen Spielers versteckt (z. B. ein Lichtkegel
    /// einer Zusatzrolle): der Schatten muss dann öffentlich neu gezeichnet werden, auch bei gleichem Radius.</summary>
    internal static bool ForceOwnShadow;

    internal static void Reset() { Needed = false; VisionShadow.Reset(); }

    private const float NightConeWidth = 0.3f;        // Werewolf.ConeWidth
    private static bool nightResolved;
    private static Func<bool> nightActive;
    private static Func<ShipStatus, float> nightRadius;

    /// <summary>Werwolf-Nacht: alle Crewmates gehen mit Taschenlampe.</summary>
    private static bool WolfNight()
    {
        if (!nightResolved)
        {
            nightResolved = true;
            var t = ModTypes.Find("UnknownsCollection.Werewolf");
            if (t != null)
            {
                nightActive = Bind<Func<bool>>(AccessTools.Method(t, "WolfDarkActive", Type.EmptyTypes));
                nightRadius = Bind<Func<ShipStatus, float>>(AccessTools.Method(t, "TorchRadius", new[] { typeof(ShipStatus) }));
                SelfCheck.Note("UC Werewolf.WolfDarkActive()", nightActive != null);
                SelfCheck.Note("UC Werewolf.TorchRadius()", nightRadius != null);
            }
        }
        if (nightActive == null || !nightActive()) return false;
        if (nightRadius == null) SelfCheck.Gap("UC Werewolf.TorchRadius()");
        return true;
    }

    private static T Bind<T>(MethodInfo m) where T : Delegate
    {
        try { return m != null && m.IsStatic ? (T)m.CreateDelegate(typeof(T)) : null; } catch { return null; }
    }

    internal static float CrewRadiusNow(ShipStatus ship)
    {
        var o = GameOptionsManager.Instance.currentNormalGameOptions;
        if (Trickster.trickster != null && Trickster.lightsOutTimer > 0f)
        {
            float lerp = 1f;
            if (Trickster.lightsOutDuration - Trickster.lightsOutTimer < 0.5f) lerp = Mathf.Clamp01((Trickster.lightsOutDuration - Trickster.lightsOutTimer) * 2f);
            else if (Trickster.lightsOutTimer < 0.5f) lerp = Mathf.Clamp01(Trickster.lightsOutTimer * 2f);
            return Mathf.Lerp(ship.MinLightRadius, ship.MaxLightRadius, 1f - lerp) * o.CrewLightMod;
        }
        return TheOtherRoles.Patches.ShipStatusPatch.GetNeutralLightRadius(ship, false);
    }

    internal static void Collect(PlayerControl local)
    {
        Needed = false;
        var ship = ShipStatus.Instance;
        if (!PassState.Alive(ship) || !PassState.Alive(local) || local.Data == null || local.Data.IsDead) return;
        var light = local.lightSource;
        if (!PassState.Alive(light)) return;
        RealRadius = light.viewDistance;
        bool night = WolfNight();
        try { CrewRadius = night ? nightRadius(ship) : CrewRadiusNow(ship); } catch { CrewRadius = RealRadius; }
        if (!float.IsFinite(CrewRadius)) CrewRadius = RealRadius;
        bool cone = light.useFlashlight, publicCone = night || cone && GameOptionsManager.Instance.currentGameOptions.GameMode == AmongUs.GameOptions.GameModes.HideNSeek;
        bool otherCone = cone != publicCone || night && Mathf.Abs(light.flashlightSize - NightConeWidth) > 0.01f;
        Needed = CrewRadius < RealRadius - 0.01f || ForceOwnShadow || otherCone;
        if (Needed) VisionShadow.Prepare(light, Mathf.Min(CrewRadius, RealRadius), publicCone, night ? NightConeWidth : light.flashlightSize);
    }
}
