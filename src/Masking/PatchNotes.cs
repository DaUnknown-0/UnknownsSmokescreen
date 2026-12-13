// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Patchnotes von "TOR - Host Tools" zeigen Zuschauern, dass der Streamer Host-Werkzeuge nutzt. Sie erscheinen in
// Lagen, in denen sonst das fertige Spielbild übernommen wird (Hauptmenü). Solange eine dieser Tafeln offen ist,
// läuft deshalb auch dort der öffentliche Durchgang:
//   - Update-Ankündigung von Host Tools (HostFixUpdater.CoShowAnnouncement, eine Kopie von AnnouncementPopUp): wird
//     von Kameras gezeichnet, ihre Renderer werden abgeschaltet.
//   - "New in TOR - Host Tools x" (Forgotten Fixes, WhatsNew, Canvas "UTSWhatsNew"): Overlay-Canvas, den der
//     öffentliche Durchgang ohnehin nicht zeichnet.
//   - Update-Notizen im Mod Manager (Forgotten Fixes, Canvas "ModManagerUI", Text aus
//     HostFixUpdater.GetReleaseNotes): ebenfalls Overlay-Canvas.
// Kein fester Verweis auf die beiden Mods; ohne sie findet die Suche nichts.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class PatchNotes
{
    // steht in allen Sprachen in Titel und Text der Tafeln
    private const string Marker = "Host Tools";

    private static readonly List<GameObject> popups = new();
    // Ankündigungsfenster, die Inhalt bekommen haben (AnnouncementSeen). Eine Suche je Bild über den Typ kostet rund
    // 0,45 ms, die Liste ist fast immer leer.
    private static readonly List<AnnouncementPopUp> seen = new();
    /// <summary>Ließ sich der Patch nicht anbringen, wird doch je Bild gesucht.</summary>
    internal static bool HookFailed;
    /// <summary>Ist in diesem Bild eine Tafel offen? Dann läuft der öffentliche Durchgang nur ihretwegen.</summary>
    internal static bool Open { get; private set; }

    private static bool resolved;
    private static PropertyInfo updaterInstance;
    private static MethodInfo updaterHasUpdate, updaterNotes;

    /// <summary>Einmal je Bild. <paramref name="safeLage"/>: nur dort können die Tafeln erscheinen und muss
    /// deswegen umgeschaltet werden.</summary>
    internal static bool Scan(bool safeLage)
    {
        popups.Clear();
        Open = false;
        if (!safeLage) return false;
        if (HookFailed)
            foreach (var popUp in UnityEngine.Object.FindObjectsOfType<AnnouncementPopUp>()) Saw(popUp);
        for (int i = seen.Count - 1; i >= 0; i--)
        {
            if (!PassState.Alive(seen[i])) { seen.RemoveAt(i); continue; }
            var go = seen[i].gameObject;
            if (go.activeInHierarchy && Mentions(go)) popups.Add(go);
        }
        var card = GameObject.Find("UTSWhatsNew");
        Open = popups.Count > 0
               || PassState.Alive(card) && Mentions(card)
               || PassState.Alive(GameObject.Find("ModManagerUI")) && ManagerShowsNotes();
        return Open;
    }

    internal static void Saw(AnnouncementPopUp popUp)
    {
        if (!PassState.Alive(popUp)) return;
        foreach (var known in seen)
            if (known.Pointer == popUp.Pointer) return;
        seen.Add(popUp);
    }

    /// <summary>Im öffentlichen Durchgang: die von Kameras gezeichneten Tafeln abschalten. Die Renderer werden jedes
    /// Mal neu gesucht (nicht über Trees), weil die Tafel ihren Inhalt erst nach dem Öffnen aufbaut.</summary>
    internal static void Hide()
    {
        foreach (var go in popups)
        {
            if (!PassState.Alive(go)) continue;
            foreach (var r in go.GetComponentsInChildren<Renderer>()) PassState.Hide(r);
        }
    }

    private static bool Mentions(GameObject root)
    {
        foreach (var text in root.GetComponentsInChildren<TMP_Text>())
            if (PassState.Alive(text) && (text.text ?? "").IndexOf(Marker, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    /// <summary>Der Mod Manager zeigt die Notizen einer Mod nur, wenn für sie ein Update bereitsteht.</summary>
    private static bool ManagerShowsNotes()
    {
        if (!resolved)
        {
            resolved = true;
            var t = AccessTools.TypeByName("HostFixPlugin.HostFixUpdater");
            if (t != null)
            {
                updaterInstance = AccessTools.Property(t, "Instance");
                updaterHasUpdate = AccessTools.Method(t, "HasUpdate", Type.EmptyTypes);
                updaterNotes = AccessTools.Method(t, "GetReleaseNotes", Type.EmptyTypes);
            }
        }
        if (updaterInstance == null || updaterHasUpdate == null || updaterNotes == null) return false;
        var updater = updaterInstance.GetValue(null);
        if (updater == null) return false;
        return updaterHasUpdate.Invoke(updater, null) is true
               && updaterNotes.Invoke(updater, null) is string notes && notes.Trim().Length > 0;
    }
}
