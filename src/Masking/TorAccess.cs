// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Nicht öffentliche Teile von TOR, einmal per Reflection aufgelöst. Fehlt ein Ziel (andere TOR-Fassung), meldet
// die Selbstprüfung es beim Start (SelfCheck), und die Regel wirft in der Lage, in der sie gebraucht würde, eine
// MaskGapException: das Bild ist dann ungültig ("Im Zweifel dicht"). Kein Ziel entfällt still.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TheOtherRoles;
using TheOtherRoles.Objects;
using UnityEngine;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsSmokescreen.Masking;

internal static class TorAccess
{
    private static readonly Type mapOptions = Lookup("TheOtherRoles.TORMapOptions");
    private static FieldInfo fHideNames = Field(mapOptions, "hidePlayerNames");
    private static FieldInfo fGhostsSeeVotes = Field(mapOptions, "ghostsSeeVotes");
    private static FieldInfo fPlayerIcons = Field(mapOptions, "playerIcons");
    private static FieldInfo fCamerasToAdd = Field(mapOptions, "camerasToAdd");
    private static readonly Type trapType = Lookup("TheOtherRoles.Objects.Trap");
    private static FieldInfo fTraps = Field(trapType, "traps");
    private static FieldInfo fTrapObject = Field(trapType, "trap");
    private static FieldInfo fBoxObject = Field(typeof(JackInTheBox), "gameObject");
    private static FieldInfo fSilhouetteEveryone = Field(typeof(Silhouette), "visibleForEveryOne");
    private static FieldInfo fPortalObject = Field(typeof(Portal), "portalGameObject");
    private static readonly Type draftType = Lookup("TheOtherRoles.Modules.RoleDraft");
    private static FieldInfo fDraftRunning = Field(draftType, "isRunning");
    private static FieldInfo fDraftButtons = Field(draftType, "buttons");
    private static FieldInfo fDraftFeed = Field(draftType, "feedText");
    private static readonly Type meetingPatch = Lookup("TheOtherRoles.Patches.MeetingHudPatch");
    private static FieldInfo fExtraText = Field(meetingPatch, "meetingExtraButtonText");
    private static readonly Type settingsHud = Lookup("TheOtherRoles.HudManagerUpdate");
    private static FieldInfo fSettingsTexts = Field(settingsHud, "settingsTMPs");
    private static FieldInfo fSummaryText = Field(settingsHud, "summaryTMP");
    private static FieldInfo fSettingsBack = Field(settingsHud, "settingsBackground");
    private static FieldInfo fSummaryBack = Field(settingsHud, "summaryBackground");
    private static readonly Type buttonsType = Lookup("TheOtherRoles.HudManagerStartPatch");
    private static FieldInfo fGarlicButton = Field(buttonsType, "garlicButton");

    /// <summary>Der Garlic-Knopf: jeder lebende Spieler hat ihn, solange Knoblauch aktiv ist und er noch keinen gelegt
    /// hat, unabhängig von der Rolle. Er darf deshalb öffentlich bleiben. Fehlt das Ziel, ist er null (Knopf fehlt
    /// dann öffentlich wie bisher).</summary>
    internal static CustomButton GarlicButton()
    {
        try { return fGarlicButton?.GetValue(null) as CustomButton; } catch { return null; }
    }

    /// <summary>Texte von TORs Einstellungs- und Zusammenfassungsliste im Spiel (öffentliche Wahrheit). Fehlt das Ziel,
    /// gilt nichts als Einstellungstext: die Liste fehlt dann öffentlich mit (dicht).</summary>
    internal static bool IsSettingsText(GameObject go)
    {
        try
        {
            if (fSettingsTexts?.GetValue(null) is TMPro.TextMeshPro[] arr)
                foreach (var t in arr) if (Alive(t) && t.gameObject.Pointer == go.Pointer) return true;
            if (fSummaryText?.GetValue(null) is TMPro.TextMeshPro s && Alive(s) && s.gameObject.Pointer == go.Pointer) return true;
        }
        catch { }
        return false;
    }

    /// <summary>Gehört das Objekt zu TORs Einstellungs- oder Zusammenfassungsliste (Texte und Hintergrund)?</summary>
    internal static bool IsSettingsList(GameObject go) => Is(fSettingsBack, go) || Is(fSummaryBack, go) || IsSettingsText(go);

    private static bool Is(FieldInfo f, GameObject go)
    {
        try { return f?.GetValue(null) is GameObject x && Alive(x) && x.Pointer == go.Pointer; }
        catch { return false; }
    }

    private static Type Lookup(string name)
    {
        var t = ModTypes.Find(name);
        SelfCheck.Note("TOR " + name, t != null);
        return t;
    }

    private static FieldInfo Field(Type t, string name)
    {
        var f = t != null ? AccessTools.Field(t, name) : null;
        SelfCheck.Note($"TOR {t?.Name ?? "?"}.{name}", f != null);
        return f;
    }

    /// <summary>Erzwingt die Auflösung aller Ziele (statischer Konstruktor) für die Selbstprüfung beim Start.</summary>
    internal static void Touch() { _ = fDraftFeed; }

    private static bool Alive(UnityEngine.Object o) => PassState.Alive(o);

    /// <summary>Unbekannt (Feld fehlt) gilt als "Namen ausgeblendet": öffentlich fehlen dann fremde Namen, das ist
    /// dicht und verrät nichts.</summary>
    internal static bool HidePlayerNames => fHideNames == null || fHideNames.GetValue(null) is bool b && b;

    /// <summary>Unbekannt gilt als "Geister sehen keine Farben" (die strengere Fassung).</summary>
    internal static bool GhostsSeeVotes => fGhostsSeeVotes != null && fGhostsSeeVotes.GetValue(null) is bool b && b;

    internal static Dictionary<byte, PoolablePlayer> PlayerIcons(bool needed)
    {
        if (fPlayerIcons == null) { if (needed) SelfCheck.Gap("TORMapOptions.playerIcons"); return null; }
        return fPlayerIcons.GetValue(null) as Dictionary<byte, PoolablePlayer>;
    }

    internal static void HideTraps()
    {
        if (fTraps == null || fTrapObject == null) SelfCheck.Gap("Trap.traps");
        if (fTraps.GetValue(null) is not IList traps) return;
        foreach (var t in traps)
            if (fTrapObject.GetValue(t) is GameObject go) Trees.Hide(go);
    }

    internal static void HideBoxes()
    {
        var boxes = JackInTheBox.AllJackInTheBoxes;
        if (boxes == null || boxes.Count == 0) return;
        if (fBoxObject == null) SelfCheck.Gap("JackInTheBox.gameObject");
        foreach (var box in boxes)
            if (box != null && fBoxObject.GetValue(box) is GameObject go) Trees.Hide(go);
    }

    internal static void HidePrivateSilhouettes()
    {
        var list = Silhouette.silhouettes;
        if (list == null || list.Count == 0) return;
        if (fSilhouetteEveryone == null) SelfCheck.Gap("Silhouette.visibleForEveryOne");
        foreach (var s in list)
            if (s != null && fSilhouetteEveryone.GetValue(s) is bool everyone && !everyone && Alive(s.gameObject)) Trees.Hide(s.gameObject);
    }

    internal static void HidePortal(Portal p)
    {
        if (fPortalObject == null) SelfCheck.Gap("Portal.portalGameObject");
        if (fPortalObject.GetValue(p) is GameObject go) Trees.Hide(go);
    }

    internal static void HideNewCameras()
    {
        if (fCamerasToAdd == null) SelfCheck.Gap("TORMapOptions.camerasToAdd");
        if (fCamerasToAdd.GetValue(null) is not IList cams) return;
        foreach (var c in cams)
            if (c is SurvCamera cam && Alive(cam)) Trees.Hide(cam.gameObject);
    }

    /// <summary>Meeting: Zusatzknopf des Swappers ("Confirm Swap", "Swaps: n") bzw. des Mayors ("Double Vote").
    /// TOR hängt ihn an ein namenloses Objekt unter dem ersten "PhoneUI" der Szene; gefunden über seinen Text.</summary>
    internal static void HideMeetingExtra(bool needed)
    {
        if (fExtraText == null) { if (needed) SelfCheck.Gap("MeetingHudPatch.meetingExtraButtonText"); return; }
        if (fExtraText.GetValue(null) is TMPro.TMP_Text t && Alive(t) && Alive(t.transform.parent))
            Trees.Hide(t.transform.parent.gameObject);
    }

    /// <summary>Läuft gerade die Rollenauswahl? Fehlt das Feld, gilt jedes Intro als mögliche Auswahl und wird
    /// ungültig gemeldet (die Auswahl zeigt Rollennamen).</summary>
    internal static bool DraftRunning(bool inIntro)
    {
        if (fDraftRunning == null) { if (inIntro) SelfCheck.Gap("RoleDraft.isRunning"); return false; }
        return fDraftRunning.GetValue(null) is bool b && b;
    }

    /// <summary>Rollenauswahl: Knöpfe mit Rollennamen (nur der Wählende sieht sie) und der Verlauf mit der eigenen
    /// Zeile "You: Rolle".</summary>
    internal static void Draft(int frame, IntroCutscene intro)
    {
        // Grundfarbe der Draft-Texte kommt von TeamTitle, das das Intro für Impostoren rot färbt (draft1, Kopie B).
        // Öffentlich gilt die Crew-Farbe; Farben im Text selbst ("Welcome" weiß, "You!" blinkend) sieht jeder gleich.
        if (Alive(intro) && Alive(intro.TeamTitle))
        {
            var c = intro.TeamTitle.color;
            PassState.TextColor(intro.TeamTitle, new Color(Rules.CrewIntro.r, Rules.CrewIntro.g, Rules.CrewIntro.b, c.a));
        }
        if (fDraftButtons == null || fDraftFeed == null) SelfCheck.Gap("RoleDraft.buttons/feedText");
        if (fDraftButtons.GetValue(null) is IList list)
            foreach (var o in list)
                if (o is ActionButton b && Alive(b)) Trees.Hide(b.gameObject);
        // Verlauf "Player's Picks": die eigene Zeile ("You: <Rolle>") nennt die gewählte Rolle (RoleDraft.cs, Zeile 351).
        if (fDraftFeed.GetValue(null) is TMPro.TMP_Text feed && Alive(feed))
            Twins.Text(feed, Names.DraftFeed(Texts.Of(feed)), new Color(Rules.CrewIntro.r, Rules.CrewIntro.g, Rules.CrewIntro.b, Texts.ColorOf(feed).a), frame);
    }

    private static readonly Il2CppSystem.Collections.Generic.List<GameObject> roots = new();
    private static readonly List<SpriteRenderer> souls = new();
    private static long nextSoulScan;

    /// <summary>Seer: Seelen am Todesort (namenlose Wurzelobjekte mit dem Seelen-Sprite). Neu gesucht einmal je
    /// Sekunde und in den zwei Sekunden nach einem Rauswurf in jedem Bild.</summary>
    internal static void HideSeerSouls()
    {
        long now = Environment.TickCount64;
        bool fresh = Alive(ExileController.Instance) || now - lastExile < 2000;
        if (Alive(ExileController.Instance)) lastExile = now;
        if (fresh || now >= nextSoulScan)
        {
            nextSoulScan = now + 1000;
            souls.Clear();
            Sprite soul = null;
            try { soul = Seer.getSoulSprite(); } catch { }
            if (Alive(soul))
            {
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects(roots);
                foreach (var go in roots)
                {
                    if (!Alive(go)) continue;
                    var r = go.GetComponent<SpriteRenderer>();
                    if (Alive(r) && Alive(r.sprite) && r.sprite.Pointer == soul.Pointer) souls.Add(r);
                }
            }
        }
        foreach (var r in souls) if (Alive(r)) PassState.Hide(r);
    }

    private static long lastExile = -10000;
}
