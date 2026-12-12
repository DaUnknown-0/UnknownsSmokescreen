// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Sichtradius. Impostoren (und Rollen mit Impostor-Sicht, der Lighter, der Lawyer) sehen weiter als ein
// gewöhnlicher Crewmate, beim Lichtausfall besonders deutlich. Öffentlich gilt deshalb der Crew-Radius, wenn er
// kleiner ist als der echte (min(echt, crew)): mehr Dunkel ist immer sicher. Ist der Crew-Radius größer
// (Sonnenbrille), bleibt der echte; das zeigt höchstens den Modifier, nie Rolle oder Team.
using System;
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
        try { CrewRadius = CrewRadiusNow(ship); } catch { CrewRadius = RealRadius; }
        if (!float.IsFinite(CrewRadius)) CrewRadius = RealRadius;
        Needed = CrewRadius < RealRadius - 0.01f || ForceOwnShadow;
        if (Needed) VisionShadow.Prepare(light, Mathf.Min(CrewRadius, RealRadius));
    }

    internal static void BeforeCamera(Camera original, Camera proxy) { }

    internal static void AfterPass() { }
}
