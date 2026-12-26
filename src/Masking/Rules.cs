// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Die Regeln: was im öffentlichen Durchgang fehlt, anders lautet oder anders gefärbt ist. Öffentlich ist der
// lokale Spieler immer ein gewöhnlicher TOR-Crewmate (weißer Name, Rollenzeile "Crewmate", Taskzeile
// "Crewmate: Find the Impostors", keine Rollenknöpfe). Jede Regel nennt ihre Fundstelle in TOR oder im
// Grundspiel.
//
// Jede Regel schreibt nur über PassState oder Twins. Eine Ausnahme in einer Regel macht das ganze Bild ungültig
// (MaskRunner), es wird keine Regel still übersprungen.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TheOtherRoles;
using TheOtherRoles.Objects;
using TMPro;
using UnityEngine;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsSmokescreen.Masking;

internal static class Rules
{
    private static bool Alive(UnityEngine.Object o) => PassState.Alive(o);
    private static int frame;
    private static PlayerControl local;
    private static bool localDead;

    internal static readonly Color CrewName = Color.white;          // RoleInfo.crewmate.color
    internal static readonly Color CrewIntro = Palette.CrewmateBlue;   // Intro-Farbe der Crew
    internal const string CrewTitle = "Crewmate";

    internal static void SceneChanged()
    {
        infoCache.Clear();
        taskTab = null;
        flashTexts.Clear(); rootClones.Clear(); rootChildren = -1;
        crewLineup.Clear();
        lineupIntro = IntPtr.Zero;
        IntroPlayers.Clear();
        footprints = null;
        killOverlayByMe = false;
        lastTaskSource = null;
        areaChildren = null;
        sealedLooks.Clear(); futureSealed.Clear(); plainVentSprite = null; killExtras.Clear(); killWindowUntil = 0;
        mapPlaces = mapRoots = null; roleVents.Clear();
        Texts.Clear(); Children.Clear();
        OwnLook.Reset();
        OwnTasks.Reset();
        HudRules.SceneChanged();
        ChatRules.SceneChanged();
        Vision.Reset();
    }

    /// <summary>Ende des letzten Intros (Environment.TickCount64), für Regeln, die kurz danach greifen.</summary>
    internal static long IntroEndedAt = long.MinValue / 2;

    internal static void Collect(int f)
    {
        frame = f;
        local = PlayerControl.LocalPlayer;
        bool haveLocal = Alive(local) && local.Data != null;
        localDead = haveLocal && local.Data.IsDead;
        Vision.ForceOwnShadow = false;

        // Anmeldestelle für andere Mods (PublicFrame.RegisterPrivate): gilt in jeder Lage des Durchgangs.
        PrivateRegistry.Apply();
        PatchNotes.Hide();
        if (Alive(Lage.Intro)) Intro(Lage.Intro);
        if (!haveLocal) return;

        OwnLook.Look(local, localDead, frame);
        Players();
        var meeting = MeetingHud.Instance;
        if (Alive(meeting)) Meeting(meeting);
        Hud();
        Hints();
        Map();
        WorldObjects();
        Vents();
        SealedVents();
        CollectionRules.Apply();
        HalloweenRules.Apply();
        Vision.Collect(local);
        OwnLook.Apply(local, ownInfo, frame);
        NightfallRules.Apply(localDead);
    }

    // ---- Namen und Rollenzeilen ------------------------------------------------------------------------------

    // Namenstext -> Zeile "Info" daneben. Der Namenstext steht mit im Eintrag und hält so den Schlüssel fest.
    private static readonly Dictionary<IntPtr, (TMP_Text name, TMP_Text info)> infoCache = new();

    private static TMP_Text InfoBeside(TMP_Text name)
    {
        if (infoCache.TryGetValue(name.Pointer, out var cached) && Alive(cached.info)) return cached.info;
        var parent = name.transform.parent;
        if (!Alive(parent)) return null;
        var t = parent.FindChild("Info");
        var tmp = Alive(t) ? t.GetComponent<TMP_Text>() : null;
        if (Alive(tmp)) infoCache[name.Pointer] = (name, tmp);
        return tmp;
    }

    private static readonly int OutlineId = Shader.PropertyToID("_Outline");

    private static TMP_Text ownInfo;

    private static void Players()
    {
        ownInfo = null;
        bool hideNames = TorAccess.HidePlayerNames;
        byte myId = local.PlayerId;
        foreach (var p in Engine.Everyone)
        {
            if (!Alive(p) || !Alive(p.Info())) continue;
            var cosmetics = p.cosmetics;
            if (!Alive(cosmetics)) continue;
            byte id = p.PlayerId;
            bool me = id == myId;
            // Unsichtbarer Ninja: Impostoren und Geister sehen ihn als Schatten (Alpha 0,1, TOR RPCProcedure
            // .setInvisible), ein lebender Crewmate gar nicht. Öffentlich fehlt die ganze Figur, solange der lokale
            // Spieler lebt (als Geist sähe ihn auch ein Crewmate).
            if (!me && !localDead && Ninja.isInvisble && Alive(Ninja.ninja) && Ninja.ninja.PlayerId == id)
            {
                Trees.Hide(p.gameObject);
                continue;
            }
            var name = cosmetics.nameText;
            if (Alive(name) && me && OwnLook.Private)
            {
                // eigene Figur verwandelt oder unsichtbar: Name und Rollenzeile wie sonst
                ownInfo = InfoBeside(name);
                Twins.Text(name, OwnLook.Name, CrewName, frame, null, true, 1f);
                OwnLook.Place(name, frame);
                if (Alive(ownInfo))
                {
                    Twins.Text(ownInfo, Names.CrewInfo, CrewName, frame, null, true, 1f);
                    OwnLook.Place(ownInfo, frame);
                }
            }
            else if (Alive(name))
            {
                string real = Texts.Of(name);
                string pub = me || !hideNames ? Names.Plain(real) : "";
                Twins.Text(name, pub, CrewName, frame, real);
                var info = InfoBeside(name);
                if (Alive(info)) Twins.Text(info, me ? Names.CrewInfo : "", CrewName, frame);
                if (me) ownInfo = info;
            }
            // Ziel-Umriss (Kill-Knopf, Sheriff, Medic, Tracker ...): Materialwert am Körper
            var body = cosmetics.currentBodySprite?.BodySprite;
            if (Alive(body))
            {
                // gelesen am gezeigten Material; das eigene (.material legt es an) braucht nur, wer etwas ändert
                var mat = body.sharedMaterial;
                if (Alive(mat) && mat.Has(OutlineId) && mat.Num(OutlineId) != 0f) PassState.Float(body.material, OutlineId, 0f);
            }
        }
    }

    // ---- Meeting -----------------------------------------------------------------------------------------------

    private static void Meeting(MeetingHud meeting)
    {
        bool results = meeting.state == MeetingHud.VoteStates.Results;
        var states = meeting.playerStates;
        if (states == null) return;
        PrepareAreaNames(meeting);
        // Anonyme Stimmen: wer sie farbig sieht (Mayor mit Option, TOR MeetingPatch BloopAVoteIcon), sieht mehr als
        // ein gewöhnlicher Crewmate. Öffentlich sind sie dann grau, außer für Geister mit "Ghosts see votes".
        bool greyVotes = results && AnonymousVotes() && !(localDead && TorAccess.GhostsSeeVotes);
        if (greyVotes && Alive(meeting.SkippedVoting)) GreyVotes(meeting.SkippedVoting.transform);
        TorAccess.HideMeetingExtra(Is(Swapper.swapper) || Is(Mayor.mayor));
        for (int i = 0; i < states.Length; i++)
        {
            var area = states[i];
            if (!Alive(area)) continue;
            bool me = area.TargetPlayerId == local.PlayerId;
            var name = area.NameText;
            if (Alive(name))
            {
                string real = Texts.Of(name);
                Twins.Text(name, Names.Plain(real), CrewName, frame, real);
                var info = InfoBeside(name);
                if (Alive(info)) Twins.Text(info, me && !results ? Names.CrewMeetingInfo(local) : "", CrewName, frame);
            }
            // Guesser-Ziel ("ShootButton"), Swapper-Kästchen (Kopie von CancelButton) und Knöpfe anderer Mods an der
            // Zeile: alles, was nicht schon in der Vorlage der Stimmzeile steckt, fehlt öffentlich. Ausnahmen: die
            // Info-Zeile (eigener Zwilling) und die Stimm-Symbole im Ergebnis (öffentlich, ggf. grau).
            var kids = Children.Of(area.transform);
            for (int c = 0; c < kids.Count; c++)
            {
                var child = kids[c];
                if (!Alive(child) || !child.IsOn()) continue;
                string n = kids.Name(c);
                if (n == voteIconName) { if (greyVotes) GreyVote(child); continue; }
                if (n == "ShootButton" || n == "CancelButton(Clone)" || !areaChildren.Contains(n)) Trees.Hide(child);
            }
        }
        // Swapper "Confirm Swap" und Mayor "Double Vote": namenloser Halter mit votePlayerBase(Clone) unter PhoneUI.
        // Guesser-Auswahl: Kopie von PhoneUI direkt unter dem Meeting.
        var parts = Children.Of(meeting.transform);
        for (int c = 0; c < parts.Count; c++)
        {
            var child = parts[c];
            if (!Alive(child)) continue;
            string n = parts.Name(c);
            if (n == "PhoneUI(Clone)") Trees.Hide(child);
            else if (n == "PhoneUI") HideExtraButtons(child);
        }
    }

    private static HashSet<string> areaChildren;
    private static string voteIconName;

    /// <summary>Namen der Kinder einer frischen Stimmzeile (Vorlage MeetingHud.PlayerButtonPrefab) plus "Info".</summary>
    private static void PrepareAreaNames(MeetingHud meeting)
    {
        if (areaChildren != null) return;
        var set = new HashSet<string> { "Info" };
        var prefab = meeting.PlayerButtonPrefab;
        if (!Alive(prefab)) SelfCheck.Gap("MeetingHud.PlayerButtonPrefab");
        var tr = prefab.transform;
        for (int c = 0; c < tr.childCount; c++) set.Add(tr.GetChild(c).name);
        voteIconName = Alive(meeting.PlayerVotePrefab) ? meeting.PlayerVotePrefab.name + "(Clone)" : "\u0001";
        areaChildren = set;
    }

    private static bool AnonymousVotes()
    {
        try { return GameManager.Instance.LogicOptions.GetAnonymousVotes(); }
        catch { return true; }
    }

    private static bool greyReady;
    private static Color greyBody, greyBack, greyVisor;

    private static void GreyVotes(Transform parent)
    {
        var kids = Children.Of(parent);
        for (int c = 0; c < kids.Count; c++)
            if (Alive(kids[c]) && kids.Name(c) == voteIconName) GreyVote(kids[c]);
    }

    private static void GreyVote(Transform icon)
    {
        var r = icon.GetComponent<SpriteRenderer>();
        if (!Alive(r)) return;
        var m = r.sharedMaterial;
        if (!Alive(m)) return;
        if (!greyReady) PrepareGrey(m);
        if (m.Has(PlayerMaterial.BodyColor)) PassState.Color(m, PlayerMaterial.BodyColor, greyBody);
        if (m.Has(PlayerMaterial.BackColor)) PassState.Color(m, PlayerMaterial.BackColor, greyBack);
        if (m.Has(PlayerMaterial.VisorColor)) PassState.Color(m, PlayerMaterial.VisorColor, greyVisor);
    }

    /// <summary>Die graue Fassung eines Stimm-Symbols, einmal von PlayerMaterial selbst berechnet (wie TOR sie für
    /// anonyme Stimmen setzt), an einem eigenen, nie gezeichneten Renderer.</summary>
    private static void PrepareGrey(Material sample)
    {
        greyReady = true;
        var go = new GameObject("SmokescreenGreyProbe") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            go.SetActive(false);
            var r = go.AddComponent<SpriteRenderer>();
            r.sharedMaterial = new Material(sample);
            PlayerMaterial.SetColors(Palette.DisabledGrey, r);
            var m = r.sharedMaterial;
            greyBody = m.GetColor(PlayerMaterial.BodyColor);
            greyBack = m.GetColor(PlayerMaterial.BackColor);
            greyVisor = m.GetColor(PlayerMaterial.VisorColor);
            UnityEngine.Object.DestroyImmediate(m);
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    private static void HideExtraButtons(Transform phone)
    {
        var kids = Children.Of(phone);
        for (int c = 0; c < kids.Count; c++)
        {
            if (!Alive(kids[c]) || kids.Name(c) != "New Game Object") continue;
            var inner = Children.Of(kids[c]);
            for (int i = 0; i < inner.Count; i++)
                if (inner.Name(i) == "votePlayerBase(Clone)") { Trees.Hide(kids[c]); break; }
        }
    }

    // ---- HUD -----------------------------------------------------------------------------------------------------

    private static TMP_Text taskTab;
    private static string lastTaskSource, lastTaskPublic;

    private static void Hud()
    {
        var hud = HudManager._instance;     // nicht Instance: der Getter baut nach dem Verlassen einer Runde ein leeres HUD
        if (!Alive(hud)) return;
        // Vanilla-Knöpfe, die ein gewöhnlicher Crewmate nicht hat. Spuken (AbilityButton) hat jeder Geist.
        Trees.Hide(hud.KillButton);
        Trees.Hide(hud.SabotageButton);
        Trees.Hide(hud.ImpostorVentButton);
        if (!localDead) Trees.Hide(hud.AbilityButton);
        // Erlaubnisliste für die Knopfleiste unten rechts: öffentlich bleiben nur die Knöpfe eines gewöhnlichen
        // Crewmates (Use, Report, Pet; als Geist dazu Spuken). Alles andere fehlt, auch Knöpfe, die erst andere
        // Mods anlegen (z. B. der zweite "AbilityButton" der Engineer-Basis bei Vent-Rollen, im Spiel belegt).
        var garlic = ShowGarlic ? TorAccess.GarlicButton() : null;
        IntPtr garlicGo = garlic != null && Alive(garlic.actionButton) ? garlic.actionButton.gameObject.Pointer : IntPtr.Zero;
        if (Alive(hud.UseButton))
        {
            var bar = hud.UseButton.transform.parent;
            // Spuken nur als echter Geist (kein Report-Knopf mehr); im Zwischenzustand nach einer Wiederbelebung
            // steht sonst das Engineer-Symbol neben Report (fp3, Jackal).
            bool ghost = localDead && !(Alive(hud.ReportButton) && hud.ReportButton.IsOn());
            var kids = Alive(bar) ? Children.Of(bar) : null;
            for (int c = 0; kids != null && c < kids.Count; c++)
            {
                var child = kids[c];
                if (!Alive(child) || !child.IsOn()) continue;
                string n = kids.Name(c);
                if (n == "UseButton" || n == "ReportButton" || n == "PetButton") continue;
                if (ghost && n == "AbilityButton") continue;
                if (garlicGo != IntPtr.Zero && child.gameObject.Pointer == garlicGo) continue;
                Trees.Hide(child);
            }
        }
        // Alle TOR-Knöpfe (CustomButton), samt Abklingzeit, Ladungen und Beschriftung. Ausnahme Garlic: den hat jeder
        // lebende Spieler bei aktivem Knoblauch, er verrät keine Rolle und fehlte sonst öffentlich immer.
        var buttons = CustomButton.buttons;
        if (buttons != null)
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                if (b == null || ReferenceEquals(b, garlic) || !Alive(b.actionButton)) continue;
                Trees.Hide(b.actionButton);
            }

        // Taskreiter und Taskliste
        if (Alive(hud.TaskPanel))
        {
            if (!Alive(taskTab) && Alive(hud.TaskPanel.tab))
            {
                var t = hud.TaskPanel.tab.transform.FindChild("TabText_TMP");
                taskTab = Alive(t) ? t.GetComponent<TMP_Text>() : null;
            }
            if (Alive(taskTab)) Twins.Text(taskTab, Names.CrewTab(local), Color.white, frame);
            var list = hud.TaskPanel.taskText;
            if (Alive(list))
            {
                string real = Texts.Of(list);
                int given = local.Data.Tasks != null ? local.Data.Tasks.Count : 0;
                if (given != OwnTasks.ReadCount || !ReferenceEquals(real, lastTaskSource) && real != lastTaskSource)
                {
                    lastTaskSource = real;
                    lastTaskPublic = Names.CrewTaskList(local, real);
                }
                Twins.Text(list, lastTaskPublic, Texts.ColorOf(list), frame, real);
                FitTaskPanel(hud.TaskPanel, list);
            }
        }

        // Farbblitz von TOR (Helpers.showFlash): Seer, Medic-Schild, Snitch, Tracker ... nur der Rolle sichtbar.
        // Reaktor- und Sauerstoffalarm laufen über dieselbe Fläche, aber nicht über showFlash.
        // Der Patch auf showFlash allein reicht nicht (kat1: Blitz und Text öffentlich sichtbar, Patch ohne
        // Wirkung). Deshalb zusätzlich am Zustand erkannt: FullScreen an, durchscheinend und kein Reaktor- oder
        // Sauerstoffalarm heißt Blitz (TOR deckt höchstens zu 75 % ab; Abblenden und Draft-Hintergrund sind deckend).
        int beforeFlash = PassState.HiddenCount;
        var full = hud.FullScreen;
        if (Alive(full) && full.IsEnabled() && full.IsInScene())
        {
            bool alarm = hud.ReactorFlash != null || hud.OxyFlash != null;
            if (Environment.TickCount64 < flashUntil || (!alarm && full.Tint().a < 0.99f)) Trees.Hide(full);
        }
        // Kopien des Kill-Timer-Texts direkt am HUD: Blitztext (showFlash) und "Snitch is alive: c/t", den nur
        // böse Spieler sehen. Ausgenommen sind die Texte von TORs Einstellungsliste (F1, öffentliche Wahrheit).
        var root = hud.transform;
        if (root.Kids() != rootChildren && Alive(hud.KillButton) && Alive(hud.KillButton.cooldownTimerText))
        {
            rootChildren = root.childCount;
            rootClones.Clear();
            string clone = hud.KillButton.cooldownTimerText.name + "(Clone)";
            for (int c = 0; c < rootChildren; c++)
            {
                var child = root.GetChild(c);
                if (Alive(child) && child.name == clone && !TorAccess.IsSettingsText(child.gameObject)) rootClones.Add(child.gameObject);
            }
        }
        for (int i = 0; i < rootClones.Count; i++) Trees.Hide(rootClones[i]);
        for (int i = flashTexts.Count - 1; i >= 0; i--)
        {
            if (!Alive(flashTexts[i])) { flashTexts.RemoveAt(i); continue; }
            Trees.Hide(flashTexts[i]);
        }
        LastFlashHidden = PassState.HiddenCount - beforeFlash;

        // Chat: in der Spielphase öffentlich ganz aus, im Meeting nur mit öffentlichen Blasen (ChatRules).
        if (Alive(hud.Chat)) ChatRules.Apply(hud.Chat, localDead);

        // Tötungsanimation, wenn der lokale Spieler der Täter ist (Impostor, Sheriff, Jackal ...)
        // Zusätzlich am Zustand erkannt (kat2: der Prefix allein griff nicht): offen und der lokale Spieler lebt,
        // dann ist er nicht das Opfer, also Täter oder Zuschauer einer Rolle; ein Crewmate sieht das nie.
        if (Alive(hud.KillOverlay))
        {
            if (hud.KillOverlay.IsOpen) { if (killOverlayByMe || !localDead) Trees.Hide(hud.KillOverlay); }
            else if (Environment.TickCount64 >= killWindowUntil) killOverlayByMe = false;
        }
        KillExtras(hud);
        if (Lage.InRound) HudRules.Apply(hud, localDead);

        // Tragbare Rollen-Minispiele (Hacker: Vitalwerte und Türprotokoll, Security Guard: Kameras)
        var game = Minigame.Instance;
        if (Alive(game))
        {
            if (Same(game, Hacker.vitals) || Same(game, Hacker.doorLog) || Same(game, SecurityGuard.minigame))
                Trees.Hide(game.gameObject);
            else CameraScreens.Collect(game);
        }
    }

    private static bool Same(UnityEngine.Object a, UnityEngine.Object b) => Alive(a) && Alive(b) && a.Pointer == b.Pointer;

    internal static long flashUntil;
    /// <summary>Für Testläufe: Aufrufe von showFlash und vom Blitz versteckte Renderer im letzten Durchgang.</summary>
    internal static int FlashCalls, LastFlashHidden;
    internal static readonly List<TMP_Text> flashTexts = new();
    private static readonly List<GameObject> rootClones = new();
    private static int rootChildren = -1;
    internal static bool killOverlayByMe;
    internal static int KillOverlayCalls, killRootCount = int.MaxValue;
    internal static long killWindowUntil;
    private static readonly List<GameObject> killExtras = new();
    /// <summary>Garlic-Knopf öffentlich zeigen (Standard). Nur für Vergleichstests abschaltbar.</summary>
    internal static bool ShowGarlic = true;

    /// <summary>Nach einem Kill durch den lokalen Spieler: Objekte, die in den 5 s danach direkt am HUD entstehen
    /// (eigene Kill-Animationen anderer Mods), fehlen öffentlich, solange sie aktiv sind.</summary>
    private static void KillExtras(HudManager hud)
    {
        var root = hud.transform;
        if (Environment.TickCount64 < killWindowUntil)
            for (int c = Math.Max(0, killRootCount), n = root.Kids(); c < n; c++)
            {
                var go = root.GetChild(c).gameObject;
                if (!killExtras.Contains(go)) killExtras.Add(go);
            }
        for (int i = killExtras.Count - 1; i >= 0; i--)
        {
            var go = killExtras[i];
            if (!Alive(go)) { killExtras.RemoveAt(i); continue; }
            if (!go.IsInScene()) { if (Environment.TickCount64 >= killWindowUntil) killExtras.RemoveAt(i); continue; }
            Trees.Hide(go);
        }
    }

    // ---- Pfeile, Symbole, Messgeräte ------------------------------------------------------------------------------

    internal static readonly List<Arrow> Arrows = new();
    private static readonly HashSet<Arrow> knownArrows = new();
    private static readonly List<GameObject> scannedArrows = new();
    private static int arrowScanFrame = -100;
    /// <summary>Für Testläufe: per Suche gefundene TOR-Pfeile.</summary>
    internal static int LastScannedArrows;

    private static int arrowSweepAt = 256;

    internal static void SeeArrow(Arrow a)
    {
        if (a == null || !knownArrows.Add(a)) return;
        Arrows.Add(a);
        // Hints() räumt nur im öffentlichen Durchgang auf. Läuft keiner (Stream-Fenster aus), wüchse die Liste mit
        // jedem Pfeil der Sitzung und hielte alle fest: deshalb räumt sie sich auch beim Wachsen auf.
        if (Arrows.Count < arrowSweepAt) return;
        for (int i = Arrows.Count - 1; i >= 0; i--)
            if (Arrows[i] != a && !Alive(Arrows[i].arrow)) { knownArrows.Remove(Arrows[i]); Arrows.RemoveAt(i); }
        arrowSweepAt = Math.Max(256, Arrows.Count * 2);
    }

    private static void Hints()
    {
        for (int i = Arrows.Count - 1; i >= 0; i--)
        {
            var a = Arrows[i];
            if (a == null || !Alive(a.arrow)) { Arrows.RemoveAt(i); knownArrows.Remove(a); continue; }
            Trees.Hide(a.arrow);
        }
        // Ohne Patch gefunden (kat2: Patches auf verwaltete TOR-Methoden können ausfallen): jeder Pfeil von TOR ist ein
        // GameObject ohne Elternobjekt mit ArrowBehaviour und TORs Pfeilsprite. Neu gesucht alle 15 Bilder.
        if (Time.frameCount - arrowScanFrame >= 15)
        {
            arrowScanFrame = Time.frameCount;
            scannedArrows.Clear();
            try
            {
                var torSprite = Arrow.getSprite();
                foreach (var ab in UnityEngine.Object.FindObjectsOfType<ArrowBehaviour>())
                {
                    if (!Alive(ab) || ab.transform.parent != null) continue;
                    var img = ab.image;
                    if (Alive(img) && Alive(torSprite) && img.sprite == torSprite) scannedArrows.Add(ab.gameObject);
                }
            }
            catch (Exception e) { SelfCheck.Gap("Pfeilsuche: " + e.Message); }
        }
        for (int i = 0; i < scannedArrows.Count; i++) Trees.Hide(scannedArrows[i]);
        LastScannedArrows = scannedArrows.Count;
        // Symbole links unten (Arsonist, Bounty Hunter, Pursuer ...): TORMapOptions.playerIcons
        var icons = TorAccess.PlayerIcons(Is(Arsonist.arsonist) || Is(BountyHunter.bountyHunter));
        if (icons != null)
            foreach (var pp in icons.Values)
                if (Alive(pp)) Trees.Hide(pp);
        if (Alive(Tracker.DangerMeterParent)) Trees.Hide(Tracker.DangerMeterParent);
        // Bounty Hunter: Abklingzeit-Text am HUD
        if (Alive(BountyHunter.cooldownText)) Trees.Hide(BountyHunter.cooldownText);
    }

    // ---- Kasten der Taskliste -----------------------------------------------------------------------------------

    /// <summary>Das Grundspiel richtet Kasten und Reiter der Taskliste in jedem Bild nach dem ECHTEN Text
    /// (TaskPanelBehaviour.Update: Kasten = Textgröße plus Rand, Lage = halbe Kastengröße, Reiter rechts am Kasten,
    /// eingeklappt um die Kastenbreite nach links geschoben). Zeigt der Durchgang einen anderen Text, verriete die
    /// Kastengröße, dass Zeilen fehlen (Lovers, Modifier, Rollenzeilen, Hinweise). Deshalb bekommen Kasten, Reiter und
    /// die eingeklappte Lage im Durchgang die Maße des öffentlichen Textes. Gerechnet wird mit dem Unterschied der
    /// beiden Textgrößen, die Randwerte des Grundspiels fallen dabei heraus.</summary>
    private static void FitTaskPanel(TaskPanelBehaviour panel, TMP_Text list)
    {
        var copy = Twins.CopyOf(list, frame);
        if (!Alive(copy)) return;                                   // öffentlich steht derselbe Text
        var bg = panel.background;
        if (!Alive(bg) || !Alive(bg.sprite)) return;
        var bgT = bg.transform;
        Vector3 scale = bgT.localScale;
        if (scale.x < 0.001f || scale.y < 0.001f) return;           // leere Liste: das Grundspiel zeigt keinen Kasten
        Vector3 realSize = list.textBounds.size, pubSize = copy.textBounds.size;
        float dx = pubSize.x - realSize.x, dy = pubSize.y - realSize.y;
        if (Mathf.Abs(dx) < 0.005f && Mathf.Abs(dy) < 0.005f) return;
        var want = new Vector3(Mathf.Max(0.05f, scale.x + dx), Mathf.Max(0.05f, scale.y + dy), scale.z);
        Vector3 pos = bgT.localPosition;
        var wantPos = new Vector3(pos.x * want.x / scale.x, pos.y * want.y / scale.y, pos.z);
        PassState.LocalScale(bgT, want);
        PassState.LocalPosition(bgT, wantPos);
        if (Alive(panel.tab))
        {
            var tabT = panel.tab.transform;
            Vector3 tp = tabT.localPosition;
            PassState.LocalPosition(tabT, new Vector3(tp.x + 2f * (wantPos.x - pos.x), tp.y, tp.z));
        }
        // eingeklappt (timer 0) steht die Liste um die Kastenbreite weiter links, dazwischen SmoothStep
        float t = Mathf.Clamp01(panel.timer);
        float closed = 1f - t * t * (3f - 2f * t);
        if (closed > 0.001f)
        {
            float width = bg.sprite.bounds.size.x;
            var panelT = panel.transform;
            Vector3 pp = panelT.localPosition;
            PassState.LocalPosition(panelT, new Vector3(pp.x - width * (want.x - scale.x) * closed, pp.y, pp.z));
        }
        // die Kopien stehen noch an der alten Lage ihrer Originale
        Twins.Refollow(list, frame);
        if (Alive(taskTab)) Twins.Refollow(taskTab, frame);
    }

    // ---- Karte (Sabotagekarte ist rot und hat Sabotage-Knöpfe) -----------------------------------------------------

    private static readonly Color CrewMapColor = new(0.05f, 0.2f, 1f, 1f);

    private static void Map()
    {
        var map = MapBehaviour.Instance;
        if (!Alive(map) || !map.IsOpen) return;
        MapMarks(map);
        // Admin-Zählung von unterwegs (Hacker, Yoyo und die Knöpfe der Sondermodi öffnen sie überall, TOR Buttons.cs
        // ShowCountOverlay): ein Crewmate sieht sie nur an der Admin-Konsole. Steht der Spieler an keiner, fehlt die
        // ganze Karte öffentlich.
        // Auch an der Konsole fehlt sie, solange der Hack des Hackers läuft: dann färbt TOR die Zählsymbole in den
        // Spielerfarben (UsablesPatch, CounterAreaUpdateCountPatch).
        if (Alive(map.countOverlay) && map.countOverlay.gameObject.activeInHierarchy)
        {
            bool hack = Is(Hacker.hacker) && Hacker.hackerTimer > 0f;
            if (hack || !AtAdminConsole()) Trees.Hide(map.gameObject);
            return;                                                 // die Admin-Karte ist für jeden grün, nichts umzufärben
        }
        if (Alive(map.infectedOverlay)) Trees.Hide(map.infectedOverlay.gameObject);
        OwnTasks.Marks(map);
        var pulse = map.ColorControl;
        if (Alive(pulse))
        {
            if (Alive(pulse.rend)) { var c = pulse.rend.color; PassState.SpriteColor(pulse.rend, new Color(CrewMapColor.r, CrewMapColor.g, CrewMapColor.b, c.a)); }
            if (Alive(pulse.mesh)) { var m = pulse.mesh.material; if (Alive(m) && m.HasProperty(ColorId)) { var c = m.color; PassState.Color(m, ColorId, new Color(CrewMapColor.r, CrewMapColor.g, CrewMapColor.b, c.a)); } }
        }
    }

    private static readonly int ColorId = Shader.PropertyToID("_Color");

    // Kartenpunkte. TOR und andere Mods hängen ihre Punkte als Kopien von HerePoint neben HerePoint (Snitch, Trapper,
    // Lawyer, Lovers) oder direkt an die Karte. Öffentlich bleibt, was schon in der Kartenvorlage steckt, dazu die
    // Punkte, die jeder sieht. Alles andere fehlt, auch Punkte, die erst künftige Mods anlegen.
    private static HashSet<string> mapPlaces, mapRoots;
    private static readonly HashSet<string> roleVents = new();
    private static int roleVentFrame = -100;

    private static void MapMarks(MapBehaviour map)
    {
        var here = map.HerePoint;
        var space = Alive(here) ? here.transform.parent : null;
        if (!Alive(space)) SelfCheck.Gap("MapBehaviour.HerePoint");
        if (mapPlaces == null)
        {
            var ship = ShipStatus.Instance;
            var prefab = Alive(ship) ? ship.MapPrefab : null;
            var there = Alive(prefab) && Alive(prefab.HerePoint) ? prefab.HerePoint.transform.parent : null;
            if (!Alive(there)) SelfCheck.Gap("ShipStatus.MapPrefab");
            mapPlaces = Children.NamesOf(there);
            mapPlaces.Add("Atlas_FunPing");                         // Zuschauerpunkt der Atlas-Karten, für alle
            mapRoots = Children.NamesOf(prefab.transform);
            mapRoots.Add("Atlas_VCrisisNoise");                     // Funkstörung der Krisen, für alle
            mapRoots.Add("UTSMapLangDropdown");                     // Sprachwahl der Karte (Forgotten Fixes), für alle
        }
        // Lüftungen, die TOR nur dem Trickster und Geistern auf die Karte setzt (ShowVentsOnMap)
        if (frame - roleVentFrame >= 15)
        {
            roleVentFrame = frame;
            roleVents.Clear();
            var ship = ShipStatus.Instance;
            if (Alive(ship) && ship.AllVents != null)
                foreach (var v in ship.AllVents)
                    if (Alive(v) && v.name.StartsWith("JackInThe", StringComparison.Ordinal)) roleVents.Add("vent " + v.Id + " icon");
        }
        var kids = Children.Of(space);
        for (int c = 0; c < kids.Count; c++)
        {
            var child = kids[c];
            if (!Alive(child) || !child.IsOn() || child.Pointer == here.transform.Pointer) continue;
            string n = kids.Name(c);
            if (mapPlaces.Contains(n)) continue;
            // Meldepunkt der Karte (Forgotten Fixes): sehen alle
            if (n.StartsWith("UsefulMapPing_", StringComparison.Ordinal)) continue;
            // Lüftungssymbole: Client-Option von TOR, für jede Rolle gleich
            if (n.StartsWith("vent ", StringComparison.Ordinal) && n.EndsWith(" icon", StringComparison.Ordinal) && (localDead || !roleVents.Contains(n))) continue;
            // Alle Spieler auf der Karte: sieht jeder Geist der Crew
            if (localDead && n.StartsWith("TOR HerePoint ", StringComparison.Ordinal)) continue;
            HideUnknown("Karte", n, child);
        }
        if (space.Pointer == map.transform.Pointer) return;
        kids = Children.Of(map.transform);
        for (int c = 0; c < kids.Count; c++)
            if (Alive(kids[c]) && kids[c].IsOn() && !mapRoots.Contains(kids.Name(c))) HideUnknown("Karte", kids.Name(c), kids[c]);
    }

    private static readonly HashSet<string> unknownSeen = new();

    /// <summary>Teilbaum weglassen, den keine Liste kennt; jeder Name steht einmal je Sitzung im Log.</summary>
    internal static void HideUnknown(string where, string name, Transform t)
    {
        Trees.Hide(t);
        if (Trees.Of(t.gameObject).Length > 0 && unknownSeen.Add(where + "/" + name)) MaskLog.Info($"{where}: '{name}' ist nicht als öffentlich bekannt und fehlt im Stream.");
    }

    private static readonly List<MapConsole> adminConsoles = new();
    private static IntPtr adminShip;

    /// <summary>Steht der lokale Spieler in Reichweite einer Admin-Konsole (mit etwas Spielraum)? Im Zweifel nein.</summary>
    private static bool AtAdminConsole()
    {
        var ship = ShipStatus.Instance;
        if (!Alive(ship) || !Alive(local)) return false;
        if (adminShip != ship.Pointer)
        {
            adminShip = ship.Pointer;
            adminConsoles.Clear();
            foreach (var c in ship.GetComponentsInChildren<MapConsole>(true)) if (Alive(c)) adminConsoles.Add(c);
        }
        Vector2 me = local.GetTruePosition();
        for (int i = 0; i < adminConsoles.Count; i++)
        {
            var c = adminConsoles[i];
            if (!Alive(c)) continue;
            float reach = Mathf.Max(1f, c.usableDistance) + 0.5f;
            if (Vector2.Distance(me, c.transform.position) <= reach) return true;
        }
        return false;
    }

    // ---- Lüftungsumrisse ------------------------------------------------------------------------------------------

    private static readonly int AddColorId = Shader.PropertyToID("_AddColor");

    private static void Vents()
    {
        var ship = ShipStatus.Instance;
        if (!Alive(ship) || ship.AllVents == null) return;
        var vents = ship.AllVents;
        for (int i = 0; i < vents.Length; i++)
        {
            var v = vents[i];
            if (!Alive(v) || !Alive(v.myRend)) continue;
            var m = v.myRend.sharedMaterial;
            if (!Alive(m)) continue;
            if (m.Has(OutlineId)) PassState.Float(m, OutlineId, 0f);
            if (m.Has(AddColorId)) PassState.Color(m, AddColorId, Color.clear);
        }
    }

    // ---- Intro ------------------------------------------------------------------------------------------------------

    internal static readonly List<PoolablePlayer> IntroPlayers = new();
    private static readonly List<PoolablePlayer> crewLineup = new();
    private static IntPtr lineupIntro;
    internal static bool CreatingLineup;

    private static void Intro(IntroCutscene intro)
    {
        // Rollenauswahl (TOR RoleDraft): Titel "Currently Picking" und Verlauf sehen alle; Knöpfe und eigene Zeile nicht.
        bool drafting = TorAccess.DraftRunning(true);
        if (drafting) TorAccess.Draft(frame, intro);
        bool teamPhase = !drafting && !Lage.IntroRolePhase && Alive(intro.TeamTitle) && intro.TeamTitle.gameObject.activeInHierarchy;
        if (teamPhase)
        {
            Twins.Text(intro.TeamTitle, CrewTitle, CrewIntro, frame);
            // "Unter uns ist 1 Impostor": hat nur die Crew-Fassung. Öffentlich immer.
            if (Alive(intro.ImpostorText)) Twins.Text(intro.ImpostorText, Names.ImpostorLine(), Color.white, frame, null, true);
            if (Alive(intro.BackgroundBar))
            {
                var m = intro.BackgroundBar.material;
                if (Alive(m) && m.HasProperty(ColorId)) { var c = m.color; PassState.Color(m, ColorId, new Color(CrewIntro.r, CrewIntro.g, CrewIntro.b, c.a)); }
            }
            Lineup(intro);
        }
        if (Alive(intro.YouAreText)) Twins.Text(intro.YouAreText, Names.Plain(intro.YouAreText.text), CrewIntro, frame);
        if (Alive(intro.RoleText)) Twins.Text(intro.RoleText, CrewTitle, CrewIntro, frame);
        if (Alive(intro.RoleBlurbText)) Twins.Text(intro.RoleBlurbText, "Find the Impostors", CrewIntro, frame);
    }

    /// <summary>Crew-Aufstellung: alle Spieler, der lokale in der Mitte. Wird einmal je Intro angelegt, ist im echten
    /// Bild nie zu sehen und ersetzt im öffentlichen Durchgang die echte Aufstellung (beim Impostor nur das
    /// Impostor-Team, beim Jackal nur er selbst).</summary>
    private static void Lineup(IntroCutscene intro)
    {
        if (lineupIntro != intro.Pointer)
        {
            foreach (var p in crewLineup) if (Alive(p)) UnityEngine.Object.Destroy(p.gameObject);
            crewLineup.Clear();
            lineupIntro = intro.Pointer;
            var players = new List<PlayerControl> { local };
            foreach (var p in PlayerControl.AllPlayerControls)
                if (Alive(p) && p.PlayerId != local.PlayerId && p.Data != null && !p.Data.Disconnected) players.Add(p);
            int depth = Math.Max(1, (players.Count + 1) / 2);
            CreatingLineup = true;
            try
            {
                for (int i = 0; i < players.Count; i++)
                {
                    var icon = intro.CreatePlayer(i, depth, players[i].Data, false);
                    if (!Alive(icon)) continue;
                    icon.name = "SmokescreenCrewLineup";
                    icon.gameObject.SetActive(true);
                    foreach (var r in icon.GetComponentsInChildren<Renderer>(true)) PassState.Park(r);
                    foreach (var t in icon.GetComponentsInChildren<TMP_Text>(true)) { t.text = Names.Plain(t.text); t.color = Color.white; }
                    crewLineup.Add(icon);
                }
            }
            finally { CreatingLineup = false; }
        }
        foreach (var p in IntroPlayers) if (Alive(p)) Trees.Hide(p);
        foreach (var p in crewLineup)
            if (Alive(p))
                foreach (var r in Trees.Of(p.gameObject)) PassState.Show(r);
    }

    // ---- Welt-Objekte einzelner Rollen ------------------------------------------------------------------------------

    private static GameObject footprints;
    private static long nextFootprintLookup;

    private static void WorldObjects()
    {
        // Detective: Fußspuren (ein Halter mit allen Abdrücken)
        if (!Alive(footprints) && Environment.TickCount64 >= nextFootprintLookup)
        {
            nextFootprintLookup = Environment.TickCount64 + 1000;
            footprints = GameObject.Find("FootprintHolder");
        }
        if (Alive(footprints)) Trees.Hide(footprints);

        if (Is(Medium.medium) && Medium.souls != null)
            foreach (var s in Medium.souls) if (Alive(s)) PassState.Hide(s);
        if (Is(Seer.seer)) TorAccess.HideSeerSouls();
        if (Is(Trapper.trapper)) TorAccess.HideTraps();
        if (Is(Bomber.bomber) && !Bomber.isActive && Bomber.bomb != null)
        {
            Trees.Hide(Bomber.bomb.bomb);
            Trees.Hide(Bomber.bomb.background);
        }
        if (!JackInTheBox.boxesConvertedToVents) TorAccess.HideBoxes();
        if (Is(Yoyo.yoyo) || localDead) TorAccess.HidePrivateSilhouettes();
        if (Is(Portalmaker.portalmaker) && Portal.firstPortal != null && Portal.secondPortal == null) TorAccess.HidePortal(Portal.firstPortal);
        if (Is(SecurityGuard.securityGuard)) TorAccess.HideNewCameras();
        if (Is(Witch.witch) || Is(Vampire.vampire) || Is(Warlock.warlock)) { } // Wirkung erst öffentlich sichtbar
    }

    private static bool Is(PlayerControl p) => Alive(p) && Alive(local) && p.PlayerId == local.PlayerId;

    // ---- Security Guard: versiegelte Lüftung sieht nur er sofort, alle anderen erst nach dem nächsten Meeting -------

    private static readonly Dictionary<IntPtr, (SpriteRenderer rend, Sprite sprite, Color color)> sealedLooks = new();

    /// <summary>Vor RPCProcedure.sealVent auf dem Client des Security Guard: Aussehen der Lüftung merken.</summary>
    internal static void BeforeSeal(int ventId)
    {
        var me = PlayerControl.LocalPlayer;
        if (!Alive(me) || !Alive(SecurityGuard.securityGuard) || SecurityGuard.securityGuard.PlayerId != me.PlayerId) return;
        var ship = ShipStatus.Instance;
        if (!Alive(ship) || ship.AllVents == null) return;
        foreach (var v in ship.AllVents)
        {
            if (!Alive(v) || v.Id != ventId) continue;
            var rend = Helpers.isFungle() && v.transform.childCount > 3 ? v.transform.GetChild(3).GetComponent<SpriteRenderer>() : v.myRend;
            if (Alive(rend) && !sealedLooks.ContainsKey(v.Pointer)) sealedLooks[v.Pointer] = (rend, rend.sprite, rend.color);
            return;
        }
    }

    /// <summary>Ab dem Meeting ist die Versiegelung für alle sichtbar.</summary>
    internal static void SealsArePublic() => sealedLooks.Clear();

    private static void SealedVents()
    {
        if (Alive(MeetingHud.Instance) || Alive(ExileController.Instance)) return;
        foreach (var look in sealedLooks.Values)
        {
            if (!Alive(look.rend)) continue;
            PassState.Sprite(look.rend, look.sprite);
            PassState.SpriteColor(look.rend, look.color);
        }
        // Ohne Patch (kat2: der Prefix auf sealVent griff nicht): TOR benennt die Lüftung nur beim Security Guard in
        // "FutureSealedVent_..." um. Öffentlich bekommt sie das Bild einer gewöhnlichen Lüftung derselben Karte.
        if (Time.frameCount - sealScanFrame >= 15)
        {
            sealScanFrame = Time.frameCount;
            futureSealed.Clear();
            plainVentSprite = null;
            var ship = ShipStatus.Instance;
            if (Alive(ship) && ship.AllVents != null)
            {
                bool fungle = Helpers.isFungle();
                foreach (var v in ship.AllVents)
                {
                    if (!Alive(v)) continue;
                    var rend = fungle && v.transform.childCount > 3 ? v.transform.GetChild(3).GetComponent<SpriteRenderer>() : v.myRend;
                    if (!Alive(rend)) continue;
                    string n = v.name ?? "";
                    if (n.StartsWith("FutureSealedVent_")) { if (!sealedLooks.ContainsKey(v.Pointer)) futureSealed.Add(rend); }
                    else if (!n.StartsWith("SealedVent_") && !n.StartsWith("JackInTheBoxVent_") && plainVentSprite == null) plainVentSprite = rend.sprite;
                }
            }
        }
        for (int i = 0; i < futureSealed.Count; i++)
        {
            var rend = futureSealed[i];
            if (!Alive(rend)) continue;
            if (Alive(plainVentSprite)) PassState.Sprite(rend, plainVentSprite);
            else PassState.Hide(rend);
            PassState.SpriteColor(rend, Color.white);
        }
    }

    private static readonly List<SpriteRenderer> futureSealed = new();
    private static Sprite plainVentSprite;
    private static int sealScanFrame = -100;
}
