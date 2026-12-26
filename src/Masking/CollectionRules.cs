// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Unknown's Collection (öffentliche Zusatzrollen-Mod): Elemente, die nur der Inhaber einer Rolle sieht und die nicht
// über TORs CustomButton, TORs Arrow, die Namens- und Info-Zwillinge, die Taskliste oder die Erlaubnisliste unten
// rechts laufen. Kein fester Verweis: Typen und Felder werden per Reflection gesucht, Smokescreen läuft ohne die
// Mod. Fehlt ein Feld (anderer Stand der Mod), steht das in der Selbstprüfung, und wenn der lokale Spieler die
// betroffene Rolle hat (oder das nicht feststellbar ist), wird das Bild ungültig gemeldet.
//
// Bereits allgemein abgedeckt (hier nicht aufgeführt): UC-Knöpfe (CustomButton), Pfeile (TOR Arrow, z. B. Cursed
// Pirate), Namensfarben (Namenszwilling ist immer weiß), Info-Zeilen (auch die des King-Beraters), Taskliste (UC-
// Rollen laufen über RoleInfo), Rollenauswahl (UC-Einträge in TORs Draft), Bestätigungsblitz (Helpers.showFlash),
// Knöpfe an Stimmzeilen im Meeting (Hypnotist, Mixer, Tesla: Regel "fremde Kinder" in Rules.Meeting).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class CollectionRules
{
    private const string Ns = "UnknownsCollection.";

    private sealed class Entry
    {
        public string Label;
        public FieldInfo Field;
        /// <summary>Hat der lokale Spieler die Rolle, zu der das Element gehört? null = unbekannt.</summary>
        public Func<bool> Owner;
        /// <summary>Nur verstecken, wenn Owner zutrifft (Element ist für andere öffentlich).</summary>
        public bool OnlyForOwner;
        /// <summary>Verrät das Element die Rolle? Dann führt ein fehlendes Feld zur Lücke.</summary>
        public bool Revealing;
    }

    private static readonly List<Entry> entries = new();
    private static bool resolved;
    internal static bool Present { get; private set; }
    private static FieldInfo stalkerCone;
    private static Func<bool> stalkerOwner;
    /// <summary>Wie viele Renderer die UC-Regeln im letzten Durchgang abgeschaltet haben (für Testläufe).</summary>
    internal static int LastHidden;

    internal static void Resolve()
    {
        if (resolved) return;
        resolved = true;
        Assembly asm = null;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            if (a.GetName().Name == "UnknownsCollection") { asm = a; break; }
        if (asm == null) { MaskLog.Info("Unknown's Collection nicht geladen: keine Zusatzregeln nötig."); return; }
        Present = true;

        var impostor = (Func<bool>)LocalImpostor;
        // Weltobjekte
        Add("SaboteurTrap", "traps", impostor);                       // unsichtbar außer für Saboteur (und Impostoren)
        Add("CollectorRelics", "relics", Is("Collector", "IsLocalCollector"));
        Add("CollectorRelics", "bursts", Is("Collector", "IsLocalCollector"));
        Add("CollectorFx", "auraGo", Is("Collector", "IsLocalCollector"));
        Add("CopycatFx", "auraGo", Is("Copycat", "IsLocalCopycat"));
        Add("PoltergeistFx", "auraGo", Is("Poltergeist", "IsLocalPoltergeist"));
        Add("PoltergeistFx", "channelGo", Is("Poltergeist", "IsLocalPoltergeist"), onlyForOwner: true);
        Add("PoltergeistFx", "hexIndicatorGo", Is("Poltergeist", "IsLocalPoltergeist"), onlyForOwner: true);
        Add("SiphonerFx", "ringGo", Is("Siphoner", "IsLocalSiphoner"));
        Add("ManipulatorFx", "swirls", Is("Manipulator", "IsLocalManipulator"));
        Add("CursedPirate", "mapPoints", Is("CursedPirate", "IsLocalPirate"));
        Add("Shade", "bodyMarkers", Is("Shade", "IsLocalShade"));
        Add("Bellringer", "bells", Is("Bellringer", "IsLocalBellringer"));
        Add("SaboteurKillFx", "markerGo", Is("Saboteur", "IsLocalSaboteur"));
        Add("FollowerFx", "effects", Is("Follower", "IsLocalFollower"));
        Add("WerewolfFx", "flares", Is("Werewolf", "IsLocalWerewolf"), onlyForOwner: true);   // Verwandlungsblitz an der eigenen Figur
        Add("UCRevealFx", "effects", RecentIntro);                    // Bestätigung "du hast eine UC-Rolle"
        // HUD
        Add("PelicanHud", "bellyIcon", Is("Pelican", "IsLocalPelican"));
        Add("PelicanHud", "bellyText", Is("Pelican", "IsLocalPelican"));
        Add("PelicanHud", "huntText", Is("Pelican", "IsLocalPelican"));
        Add("GamblerUI", "panel", Is("Gambler", "IsLocalGambler"));
        Add("GamblerUI", "strip", Is("Gambler", "IsLocalGambler"));
        Add("SaboteurScanUI", "root", Is("Saboteur", "IsLocalSaboteur"));
        Add("AuditorHud", "panel", Is("Auditor", "IsLocalAuditor"));
        Add("AuditorHud", "notice", Is("Auditor", "IsLocalAuditor"));
        Add("BeaconFx", "badgeText", Is("Beacon", "IsLocalBeacon"));
        Add("BeaconFx", "vignetteGo", Is("Beacon", "IsLocalBeacon"));
        Add("TeslaIndicator", "text", HolderIs("Tesla", "tesla"));
        Add("TeslaIndicator", "iconParts", HolderIs("Tesla", "tesla"));
        Add("TeslaIndicator", "selfText", HolderIs("Tesla", "tesla"));
        Add("Stalker", "meterText", Is("Stalker", "IsLocalStalker"));
        Add("Surveyor", "hudText", Is("Surveyor", "IsLocalSurveyor"));
        Add("Illusionist", "recordIndicatorText", Is("Illusionist", "IsLocalIllusionist"));
        Add("HypnotistView", "overlay", Is("Hypnotist", "IsLocalHypnotist"));
        Add("SixthSense", "vignette", Is("SixthSense", "IsLocalCarrier"));
        Add("LastWords", "hintText", Is("LastWords", "IsLocalCarrier"));
        Add("Sleepwalker", "blackOverlay", Is("Sleepwalker", "IsLocalSleepwalker"));   // Aufwach-Bildschirm
        Add("Sleepwalker", "wakeText", Is("Sleepwalker", "IsLocalSleepwalker"));
        // Nicht rollenverratend, aber privat (Bombenträger, Opferhinweis): verstecken, ohne Lücke bei Fehlen.
        Add("ManiacDefuse", "panel", null, revealing: false);

        // Stalker: eigener Lichtkegel (zweite LightSource). Der Kegel fehlt öffentlich, der Schatten wird dafür
        // mit eigener Schattentextur neu gezeichnet (Vision.ForceOwnShadow).
        stalkerCone = AccessTools.Field(ModTypes.Find(Ns + "Stalker"), "coneLight");
        stalkerOwner = Is("Stalker", "IsLocalStalker");
        SelfCheck.Note("UC Stalker.coneLight", stalkerCone != null);
        MaskLog.Info($"Unknown's Collection erkannt: {entries.Count} Zusatzregeln.");
    }

    private static void Add(string type, string field, Func<bool> owner, bool onlyForOwner = false, bool revealing = true)
    {
        var t = ModTypes.Find(Ns + type);
        var f = t != null ? AccessTools.Field(t, field) : null;
        if (f != null && !f.IsStatic) f = null;
        SelfCheck.Note($"UC {type}.{field}", f != null);
        entries.Add(new Entry { Label = type + "." + field, Field = f, Owner = owner, OnlyForOwner = onlyForOwner, Revealing = revealing });
    }

    private static Func<bool> Is(string type, string method)
    {
        var m = AccessTools.Method(ModTypes.Find(Ns + type), method, Type.EmptyTypes);
        bool ok = m != null && m.IsStatic && m.ReturnType == typeof(bool);
        SelfCheck.Note($"UC {type}.{method}()", ok);
        if (!ok) return null;
        try { return (Func<bool>)m.CreateDelegate(typeof(Func<bool>)); }
        catch { return () => m.Invoke(null, null) is bool b && b; }
    }

    private static Func<bool> HolderIs(string type, string field)
    {
        var f = AccessTools.Field(ModTypes.Find(Ns + type), field);
        bool ok = f != null && f.IsStatic && typeof(PlayerControl).IsAssignableFrom(f.FieldType);
        SelfCheck.Note($"UC {type}.{field}", ok);
        if (!ok) return null;
        return () =>
        {
            var p = f.GetValue(null) as PlayerControl;
            var local = PlayerControl.LocalPlayer;
            return PassState.Alive(p) && PassState.Alive(local) && p.PlayerId == local.PlayerId;
        };
    }

    private static bool LocalImpostor()
    {
        var local = PlayerControl.LocalPlayer;
        return PassState.Alive(local) && local.Data != null && local.Data.Role != null && local.Data.Role.IsImpostor;
    }

    /// <summary>UC vergibt seine Rollen am Ende des Intros; die Bestätigung läuft wenige Sekunden danach.</summary>
    private static bool RecentIntro() => Environment.TickCount64 - Rules.IntroEndedAt < 20000;

    private static bool Safe(Func<bool> f)
    {
        if (f == null) return true;   // unbekannt: so behandeln, als hätte der lokale Spieler die Rolle
        try { return f(); } catch { return true; }
    }

    internal static void Apply()
    {
        int before = PassState.HiddenCount;
        if (!resolved) Resolve();
        if (!Present) return;
        foreach (var e in entries)
        {
            if (e.Field == null)
            {
                if (e.Revealing && Safe(e.Owner)) SelfCheck.Gap("UC " + e.Label);
                continue;
            }
            if (e.OnlyForOwner && !Safe(e.Owner)) continue;
            object v;
            try { v = e.Field.GetValue(null); } catch { continue; }
            HideValue(v, 0);
        }
        if (stalkerCone == null) { if (Safe(stalkerOwner)) SelfCheck.Gap("UC Stalker.coneLight"); }
        else if (stalkerCone.GetValue(null) is LightSource cone && PassState.Alive(cone) && cone.IsInScene())
        {
            if (PassState.Alive(cone.lightChild)) Trees.Hide(cone.lightChild);
            Vision.ForceOwnShadow = true;
        }
        LastHidden = PassState.HiddenCount - before;
    }

    private static readonly Dictionary<Type, FieldInfo[]> memberCache = new();

    /// <summary>Versteckt alles, was an Unity-Objekten in einem Wert steckt: Objekt, Komponente, Liste, Wörterbuch
    /// (Werte), Feld-Array, oder ein eigenes Effekt-Objekt mit GameObject-/Komponentenfeldern.</summary>
    private static void HideValue(object v, int depth)
    {
        switch (v)
        {
            case null: return;
            case GameObject go: Trees.Hide(go); return;
            case Component c: Trees.Hide(c); return;
            case string: return;
            case IDictionary d:
                foreach (var x in d.Values) HideValue(x, depth + 1);
                return;
            case IEnumerable list:
                foreach (var x in list) HideValue(x, depth + 1);
                return;
        }
        if (depth > 2) return;
        var t = v.GetType();
        if (t.IsPrimitive || t.IsEnum) return;
        if (!memberCache.TryGetValue(t, out var fields))
        {
            var found = new List<FieldInfo>();
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (typeof(GameObject).IsAssignableFrom(f.FieldType) || typeof(Component).IsAssignableFrom(f.FieldType)
                    || f.FieldType.IsArray && typeof(Component).IsAssignableFrom(f.FieldType.GetElementType()))
                    found.Add(f);
            fields = found.ToArray();
            memberCache[t] = fields;
        }
        foreach (var f in fields)
        {
            object x;
            try { x = f.GetValue(v); } catch { continue; }
            HideValue(x, depth + 1);
        }
    }
}
