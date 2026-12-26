// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Ereignisse, die die Maske kennen muss. Jeder Patch merkt sich nur etwas; keiner verändert Spielzustand,
// Rückgabewerte oder Argumente.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TheOtherRoles;
using TheOtherRoles.Objects;
using TMPro;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class MaskPatches
{
    internal static void Apply()
    {
        var h = new Harmony("com.daunknown.smokescreen.mask");
        foreach (var t in new[] { typeof(IntroSeen), typeof(IntroRole), typeof(IntroPlayer), typeof(IntroGone), typeof(EndScreenSeen),
                                  typeof(FlashSeen), typeof(ArrowSeen), typeof(ArrowUpdateSeen), typeof(KillOverlaySeen), typeof(SealSeen), typeof(SealsPublic),
                                  typeof(ChatRpcSeen), typeof(ChatOwnSeen), typeof(ChatAdded), typeof(ChatNoteAdded),
                                  typeof(AnnouncementSeen), typeof(HudSeen) })
        {
            try { h.CreateClassProcessor(t).Patch(); }
            catch (Exception e)
            {
                MaskLog.Warn($"Patch {t.Name} fehlgeschlagen: {e.Message}");
                if (t == typeof(AnnouncementSeen)) PatchNotes.HookFailed = true;
            }
        }
    }
}

/// <summary>Ein Ankündigungsfenster bekommt Inhalt: merken, PatchNotes prüft, ob es Host Tools nennt.</summary>
[HarmonyPatch]
internal static class AnnouncementSeen
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(AnnouncementPopUp), nameof(AnnouncementPopUp.CreateAnnouncementList));
        yield return AccessTools.Method(typeof(AnnouncementPopUp), nameof(AnnouncementPopUp.UpdateAnnouncementText));
    }
    static void Postfix(AnnouncementPopUp __instance) => PatchNotes.Saw(__instance);
}

[HarmonyPatch]
internal static class IntroSeen
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin));
        yield return AccessTools.Method(typeof(IntroCutscene), nameof(IntroCutscene.ShowTeam));
        yield return AccessTools.Method(typeof(IntroCutscene), nameof(IntroCutscene.BeginImpostor));
        yield return AccessTools.Method(typeof(IntroCutscene), nameof(IntroCutscene.BeginCrewmate));
    }
    [HarmonyPriority(Priority.First)]
    static void Prefix(IntroCutscene __instance) { Lage.Intro = __instance; Lage.IntroRolePhase = false; }
}

/// <summary>Rollenseite: ab hier keine Team-Aufstellung mehr. Die Teamtitel-Objekte bleiben aktiv, deshalb
/// reicht deren Zustand zur Unterscheidung nicht (duo1: eigene Figur fehlte öffentlich).</summary>
[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.ShowRole))]
internal static class IntroRole
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(IntroCutscene __instance) { Lage.Intro = __instance; Lage.IntroRolePhase = true; }
}

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CreatePlayer))]
internal static class IntroPlayer
{
    static void Postfix(PoolablePlayer __result)
    {
        if (!Rules.CreatingLineup && PassState.Alive(__result)) Rules.IntroPlayers.Add(__result);
    }
}

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.OnDestroy))]
internal static class IntroGone
{
    static void Postfix()
    {
        Lage.Intro = null;
        Rules.IntroPlayers.Clear();
        Rules.IntroEndedAt = Environment.TickCount64;
    }
}

/// <summary>Security Guard versiegelt eine Lüftung: das alte Aussehen merken (nur auf seinem Client sofort neu).</summary>
[HarmonyPatch(typeof(RPCProcedure), nameof(RPCProcedure.sealVent))]
internal static class SealSeen
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(int ventId)
    {
        try { Rules.BeforeSeal(ventId); } catch { }
    }
}

/// <summary>Gewöhnliche Chatnachricht eines Spielers über das Netz (für alle gesendet).</summary>
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
internal static class ChatRpcSeen
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(byte callId, out bool __state)
    {
        __state = callId == (byte)RpcCalls.SendChat || callId == (byte)RpcCalls.SendQuickChat;
        if (__state) ChatRules.Delivering++;
    }
    [HarmonyPriority(Priority.Last)]
    static void Postfix(bool __state) { if (__state && ChatRules.Delivering > 0) ChatRules.Delivering--; }
    static Exception Finalizer(Exception __exception, bool __state)
    {
        if (__state && __exception != null && ChatRules.Delivering > 0) ChatRules.Delivering--;
        return __exception;
    }
}

/// <summary>Eigene Chatnachricht: das Grundspiel zeigt sie lokal an und sendet sie an alle.</summary>
[HarmonyPatch]
internal static class ChatOwnSeen
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { nameof(PlayerControl.RpcSendChat), nameof(PlayerControl.RpcSendQuickChat) })
        {
            var m = AccessTools.Method(typeof(PlayerControl), name);
            if (m != null) yield return m;
        }
    }
    // Zustand merken und im Finalizer abbauen: wirft RpcSendChat, bliebe der Zähler sonst über 0, und jede spätere
    // lokale Meldung im Meeting (Trapper, Snitch, Portalmaker ...) gälte als öffentlich.
    [HarmonyPriority(Priority.First)]
    static void Prefix(out bool __state) { ChatRules.Delivering++; __state = true; }
    [HarmonyPriority(Priority.Last)]
    static Exception Finalizer(bool __state, Exception __exception)
    {
        if (__state && ChatRules.Delivering > 0) ChatRules.Delivering--;
        return __exception;
    }
}

[HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
internal static class ChatAdded
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(ChatController __instance, out IntPtr __state) => __state = SafeNewest(__instance);
    [HarmonyPriority(Priority.Last)]
    static void Postfix(ChatController __instance, IntPtr __state)
    {
        try { ChatRules.Added(__instance, __state, false); } catch { }
    }
    internal static IntPtr SafeNewest(ChatController c)
    {
        try { return ChatRules.NewestPointer(c); } catch { return IntPtr.Zero; }
    }
}

[HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChatNote))]
internal static class ChatNoteAdded
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(ChatController __instance, out IntPtr __state) => __state = ChatAdded.SafeNewest(__instance);
    [HarmonyPriority(Priority.Last)]
    static void Postfix(ChatController __instance, IntPtr __state)
    {
        try { ChatRules.Added(__instance, __state, true); } catch { }
    }
}

[HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start))]
internal static class SealsPublic
{
    static void Postfix() => Rules.SealsArePublic();
}

[HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.SetEverythingUp))]
internal static class EndScreenSeen
{
    [HarmonyPriority(Priority.First)]
    static void Prefix(EndGameManager __instance) => Lage.End = __instance;
}

[HarmonyPatch(typeof(Helpers), nameof(Helpers.showFlash))]
internal static class FlashSeen
{
    static void Prefix(float duration)
    {
        long until = Environment.TickCount64 + (long)(Math.Max(0f, duration) * 1000f) + 150;
        if (until > Rules.flashUntil) Rules.flashUntil = until;
        Rules.FlashCalls++;
    }

    static void Postfix()
    {
        try
        {
            var hud = HudManager._instance;
            if (!PassState.Alive(hud) || !PassState.Alive(hud.KillButton)) return;
            string clone = hud.KillButton.cooldownTimerText.name + "(Clone)";
            var tr = hud.transform;
            for (int i = 0; i < tr.childCount; i++)
            {
                var c = tr.GetChild(i);
                if (c.name != clone) continue;
                var t = c.GetComponent<TMP_Text>();
                if (PassState.Alive(t) && !Rules.flashTexts.Contains(t)) Rules.flashTexts.Add(t);
            }
        }
        catch { }
    }
}

[HarmonyPatch(typeof(Arrow), MethodType.Constructor, new[] { typeof(UnityEngine.Color) })]
internal static class ArrowSeen
{
    static void Postfix(Arrow __instance) => Rules.SeeArrow(__instance);
}

/// <summary>Auch Pfeile, die vor dem Laden dieses Bausteins entstanden (statische Felder), werden erfasst: jeder
/// Pfeil, der aktualisiert wird, ist bekannt.</summary>
[HarmonyPatch]
internal static class ArrowUpdateSeen
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var m in typeof(Arrow).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            if (m.Name == nameof(Arrow.Update)) yield return m;
    }

    static void Prefix(Arrow __instance) => Rules.SeeArrow(__instance);
}

[HarmonyPatch]
internal static class KillOverlaySeen
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var m in typeof(KillOverlay).GetMethods(BindingFlags.Instance | BindingFlags.Public))
            if (m.Name == nameof(KillOverlay.ShowKillAnimation) && Array.Exists(m.GetParameters(), x => x.ParameterType == typeof(NetworkedPlayerInfo)))
                yield return m;
    }

    static void Prefix(object[] __args)
    {
        try
        {
            var local = PlayerControl.LocalPlayer;
            if (!PassState.Alive(local) || local.Data == null) return;
            NetworkedPlayerInfo killer = null, victim = null;
            foreach (var a in __args)
            {
                if (a is NetworkedPlayerInfo info) { if (killer == null) killer = info; else victim ??= info; }
            }
            Rules.KillOverlayCalls++;
            if (killer != null && killer.PlayerId == local.PlayerId && (victim == null || victim.PlayerId != local.PlayerId))
            {
                Rules.killOverlayByMe = true;
                // Andere Mods ersetzen die Animation teils durch eigene Objekte am HUD: alles, was danach am HUD neu
                // entsteht, gehört öffentlich mit weg (Rules.KillExtras).
                var hud = HudManager._instance;
                if (PassState.Alive(hud))
                {
                    Rules.killRootCount = hud.transform.childCount;
                    Rules.killWindowUntil = Environment.TickCount64 + 5000;
                }
            }
        }
        catch { }
    }
}
