// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Welche Lage hat das Spiel gerade? Übernommen ("copy") wird das fertige Spielbild nur in Lagen, in denen es
// sicher keine Rolle gibt: Hauptmenü (kein Spiel), Lobby ohne laufende Runde, Endbildschirm (dort darf die
// Wahrheit stehen). Alles andere, auch jede unklare Lage, bekommt den öffentlichen Durchgang ("Im Zweifel dicht").
using System;
using InnerNet;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class Lage
{
    internal static string Name = "start";
    /// <summary>Laufendes Intro. IntroCutscene.Instance bleibt online während des ganzen Intros null, deshalb
    /// übergeben die Intro-Patches die Instanz selbst.</summary>
    internal static IntroCutscene Intro;
    internal static bool IntroRolePhase;
    internal static EndGameManager End;
    /// <summary>Runde, Intro, Meeting, Rauswurf oder unklar: alles außer Menü, Lobby und Endbildschirm.</summary>
    internal static bool InRound;

    internal static void SceneChanged()
    {
        Intro = null;
        IntroRolePhase = false;
    }

    private static bool Alive(UnityEngine.Object o) => PassState.Alive(o);

    internal static bool IsSafeToCopy()
    {
        if (Alive(End)) { Name = "endbildschirm"; return true; }
        var client = AmongUsClient.Instance;
        bool started = Alive(client) && client.GameState == InnerNetClient.GameStates.Started;
        if (Alive(Intro)) { Name = "intro"; return false; }
        if (Alive(MeetingHud.Instance)) { Name = "meeting"; return false; }
        if (Alive(ExileController.Instance)) { Name = "rauswurf"; return false; }
        if (Alive(ShipStatus.Instance) || started) { Name = "runde"; return false; }
        if (!Alive(client) || client.GameState == InnerNetClient.GameStates.NotJoined) { Name = "menü"; return true; }
        if (Alive(LobbyBehaviour.Instance)) { Name = "lobby"; return true; }
        Name = "unklar";
        return false;
    }
}
