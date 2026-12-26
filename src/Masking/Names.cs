// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Öffentliche Texte. Gebaut so, wie TOR sie für einen gewöhnlichen Crewmate baut (PlayerControlPatch
// .updatePlayerInfo, HudManagerUpdatePatch.setNameTags, Helpers.getRoleString, IntroCutscene).
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TheOtherRoles;
using UnityEngine;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsSmokescreen.Masking;

internal static class Names
{
    private static readonly Regex Markup = new("<[^>]*>", RegexOptions.Compiled);
    private static readonly Dictionary<string, string> plainCache = new();

    internal const string CrewInfo = "Crewmate";
    internal const string CrewTaskLine = "Crewmate: Find the Impostors";

    /// <summary>Name ohne Farbe und ohne Zusätze, die nur eine Rolle sieht: Herz der Lovers, § des Lawyers, $ des
    /// früheren Thiefs, Klammern des Medic-Schilds, (G)/(M)/(J) der Mafia. Der öffentliche Zusatz (L)/(D)
    /// (Option "hell/dunkel") bleibt. TOR baut den Meeting-Namen in dieser Reihenfolge (UpdatePatch.setNameTags):
    /// Mafia-Kürzel, Herz, §, $, dann " (L)"/" (D)", zuletzt die Medic-Klammern um alles. Abgebaut wird deshalb von
    /// außen nach innen: Klammern, hell/dunkel merken, Rollenzusätze, hell/dunkel wieder anhängen.</summary>
    internal static string Plain(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (plainCache.TryGetValue(text, out var hit)) return hit;
        string s = Markup.Replace(text, "");
        if (s.Length >= 2 && s[0] == '[' && s[s.Length - 1] == ']') s = s.Substring(1, s.Length - 2);
        string shade = "";
        foreach (var tag in Shades)
            if (s.EndsWith(tag, StringComparison.Ordinal)) { shade = tag; s = s.Substring(0, s.Length - tag.Length); break; }
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var suffix in Suffixes)
                if (s.EndsWith(suffix, StringComparison.Ordinal)) { s = s.Substring(0, s.Length - suffix.Length); changed = true; }
        }
        s += shade;
        if (plainCache.Count > 2048) plainCache.Clear();
        plainCache[text] = s;
        return s;
    }

    private static readonly string[] Suffixes = { " ♥", " §", " $", " (G)", " (M)", " (J)" };
    private static readonly string[] Shades = { " (L)", " (D)" };

    private static (int done, int total) Tasks(PlayerControl p)
    {
        int done = 0, total = 0;
        var tasks = p.Alive() ? p.Info()?.Tasks : null;
        if (tasks == null) return (0, 0);
        for (int i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            if (t == null) continue;
            total++;
            if (t.Complete) done++;
        }
        // Zuteilung geleert (Copycat ohne Aufgaben, tote neutrale Rollen): die gemerkte zählt
        return total > 0 ? (done, total) : OwnTasks.Count();
    }

    private static string TaskInfo(int done, int total) => total > 0 ? $"<color=#FAD934FF>({done}/{total})</color>" : "";

    private static (int done, int total) infoFor = (-1, -1), tabFor = (-1, -1);
    private static string infoText, tabText;

    internal static string CrewMeetingInfo(PlayerControl p)
    {
        var n = Tasks(p);
        if (n != infoFor) { infoFor = n; infoText = $"{CrewInfo} {TaskInfo(n.done, n.total)}".Trim(); }
        return infoText;
    }

    internal static string CrewTab(PlayerControl p)
    {
        var n = Tasks(p);
        if (n != tabFor) { tabFor = n; tabText = $"Tasks {TaskInfo(n.done, n.total)}"; }
        return tabText;
    }

    /// <summary>Taskliste ohne Rollenzeilen (ImportantTextTask: Rolle, Modifier, Lovers, Impostor-Kopf "Fake
    /// Tasks"), dafür mit der Crewmate-Zeile oben.</summary>
    internal static string CrewTaskList(PlayerControl p, string real)
    {
        try
        {
            string s = real ?? "";
            bool ghost = false;
            foreach (var t in p.myTasks)
            {
                var text = t != null ? t.TryCast<ImportantTextTask>() : null;
                if (text == null) continue;
                if (IsGhostText(text.Text)) ghost = true;
                var sb = new Il2CppSystem.Text.StringBuilder();
                text.AppendTaskText(sb);
                string line = sb.ToString();
                if (!string.IsNullOrEmpty(line)) s = s.Replace(line, "");
                if (!string.IsNullOrEmpty(text.Text)) s = s.Replace(text.Text + "\n", "").Replace(text.Text, "");
            }
            // Grundspiel-Hinweis der Rollenbasis ("Engineer Hint / Can use the vents."), z. B. bei Rollen, die
            // TOR als Engineer führt (Jackal und andere Vent-Rollen). Ein gewöhnlicher Crewmate hat keinen.
            if (p.Data != null && p.Data.Role != null)
            {
                var hint = new Il2CppSystem.Text.StringBuilder();
                p.Data.Role.AppendTaskHint(hint);
                string h = hint.ToString();
                if (!string.IsNullOrWhiteSpace(h)) s = s.Replace(h, "");
            }
            OwnTasks.Read(p);
            if (OwnTasks.Differs) s = OwnTasks.Rebuild(s);
            string head = ghost ? "<color=#FF0000FF>" + ghostCrew + "</color>\n" : "";
            return head + Helpers.cs(Color.white, CrewTaskLine) + "\n" + s.Trim('\r', '\n');
        }
        catch (Exception e)
        {
            MaskLog.Warn("Taskliste: " + e.Message);
            return Helpers.cs(Color.white, CrewTaskLine);
        }
    }

    private static string ghostCrew, ghostImpostor;

    /// <summary>Kopfzeile eines Toten ("You're dead. Finish your tasks to win."), die das Grundspiel beim Tod als
    /// ImportantTextTask an die erste Stelle setzt. TOR räumt sie in einer laufenden Runde gleich wieder ab
    /// (Helpers.refreshRoleDescription löscht jede ImportantTextTask ohne Rolle), dann fehlt sie auch einem toten
    /// Crewmate. Öffentlich steht sie deshalb genau dann, wenn sie im echten Bild steht, und immer mit dem Satz
    /// der Crew (ein toter Impostor hat einen anderen).</summary>
    private static bool IsGhostText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (ghostCrew == null)
        {
            var none = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppSystem.Object>(0);
            try { ghostCrew = Markup.Replace(TranslationController.Instance.GetString(StringNames.GhostDoTasks, none), ""); }
            catch { ghostCrew = "You're dead. Finish your tasks to win."; }
            try { ghostImpostor = Markup.Replace(TranslationController.Instance.GetString(StringNames.GhostImpostor, none), ""); }
            catch { ghostImpostor = "You're dead. You can still sabotage."; }
        }
        string plain = Markup.Replace(text, "");
        return plain == ghostCrew || plain == ghostImpostor;
    }

    private static string impostorLine;
    private static int impostorLineCount = -1;

    /// <summary>Untertitel der Crew-Fassung des Intros ("There is 1 Impostor among us").</summary>
    internal static string ImpostorLine()
    {
        int n = 1;
        try { n = GameOptionsManager.Instance.currentNormalGameOptions.NumImpostors; } catch { }
        if (impostorLine != null && impostorLineCount == n) return impostorLine;
        string s;
        try
        {
            var tc = TranslationController.Instance;
            var none = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppSystem.Object>(0);
            s = n == 1 ? tc.GetString(StringNames.NumImpostorsS, none) : tc.GetString(StringNames.NumImpostorsP, none);
            if (s.Contains("{0}")) s = s.Replace("{0}", n.ToString());
            s = Markup.Replace(s, "").Replace("[FF1919FF]", "").Replace("[]", "");
        }
        catch { s = n == 1 ? "There is 1 Impostor among us" : $"There are {n} Impostors among us"; }
        impostorLine = s;
        impostorLineCount = n;
        return s;
    }

    private static string lastFeed, lastFeedPublic;
    private const char NewLine = (char)10;

    /// <summary>Rollenauswahl-Verlauf: die eigene Zeile verliert die Rolle, alle anderen Zeilen bleiben (sie sehen
    /// alle Mitspieler genauso).</summary>
    internal static string DraftFeed(string real)
    {
        if (real == lastFeed) return lastFeedPublic;
        var lines = real.Split(NewLine);
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].StartsWith("You:", StringComparison.Ordinal)) lines[i] = "You:  Unknown Role";
        lastFeed = real;
        lastFeedPublic = string.Join(NewLine, lines);
        return lastFeedPublic;
    }
}
