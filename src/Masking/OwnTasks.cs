// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Die eigenen Aufgaben, wie sie zugeteilt wurden. Manche Rollen verlieren ihre Aufgaben: Der Auditor (Unknown's
// Collection) baut seine Liste ab und bekommt dafür erledigte Aufgaben anderer, der Copycat hat je nach Option gar keine,
// und TOR leert die Liste toter neutraler Rollen (Helpers.clearAllTasks). Ein gewöhnlicher Crewmate behält seine
// Aufgaben immer. Fehlten sie öffentlich, stünde die Rolle damit fest.
//
// Deshalb merkt sich diese Klasse Zeile, Stand und Kartenpunkte jeder zugeteilten Aufgabe. Zugeteilt ist, was in
// NetworkedPlayerInfo.Tasks steht. Fehlt eine davon in der echten Liste, zeigt der Stream die gemerkte Zeile; Aufgaben,
// die nicht zugeteilt sind, fehlen öffentlich. Für alle, die ihre Aufgaben noch haben, ändert sich nichts.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class OwnTasks
{
    private sealed class Entry
    {
        internal uint Id;
        internal byte Type;
        internal bool Done, Live;
        internal string Line;
        internal readonly List<Vector2> Places = new();
    }

    private static readonly List<Entry> list = new();
    private static readonly HashSet<string> foreign = new();        // Zeilen von Aufgaben, die nicht zugeteilt sind
    private static readonly HashSet<string> present = new();        // Zeilen der zugeteilten, die da sind
    private static IntPtr shipOf;

    /// <summary>Anzahl der Zuteilung beim letzten Lesen.</summary>
    internal static int ReadCount { get; private set; } = -1;

    /// <summary>Die echte Liste weicht von der zugeteilten ab.</summary>
    internal static bool Differs { get; private set; }

    internal static void Reset()
    {
        list.Clear(); foreign.Clear(); present.Clear();
        shipOf = IntPtr.Zero;
        ReadCount = -1;
        Differs = false;
        foreach (var r in marks) if (PassState.Alive(r)) UnityEngine.Object.Destroy(r.gameObject);
        marks.Clear();
    }

    /// <summary>Liste neu lesen. Aufgerufen, sobald sich der echte Text der Taskliste oder die Zuteilung geändert
    /// hat.</summary>
    internal static void Read(PlayerControl me)
    {
        var given = me.Data != null ? me.Data.Tasks : null;
        int count = given != null ? given.Count : 0;
        var ship = ShipStatus.Instance;
        if (!PassState.Alive(ship)) { Reset(); ReadCount = count; return; }
        if (shipOf != ship.Pointer) { Reset(); shipOf = ship.Pointer; }
        ReadCount = count;
        foreign.Clear(); present.Clear();

        if (count > 0)
        {
            var old = list.ToArray();
            list.Clear();
            for (int i = 0; i < count; i++)
            {
                var info = given[i];
                if (info == null) continue;
                var e = Array.Find(old, o => o.Id == info.Id && o.Type == info.TypeId) ?? new Entry { Id = info.Id, Type = info.TypeId };
                e.Done = info.Complete;
                e.Live = false;
                list.Add(e);
            }
        }
        else foreach (var e in list) e.Live = false;

        var mine = me.myTasks;
        for (int i = 0; mine != null && i < mine.Count; i++)
        {
            var t = mine[i];
            var task = PassState.Alive(t) ? t.TryCast<NormalPlayerTask>() : null;
            if (task == null) continue;
            string line = LineOf(task);
            uint id = task.Id;
            var e = count > 0 ? list.Find(x => x.Id == id) : null;
            if (e == null) { if (line.Length > 0) foreign.Add(line); continue; }
            e.Live = true;
            e.Line = line;
            if (line.Length > 0) present.Add(line);
            if (e.Places.Count == 0 || task.LocationDirty || e.Done != task.IsComplete) Locate(e, task);
        }

        // Smokescreen wurde erst eingeschaltet, als die Aufgaben schon weg waren: die Zuteilung eines Mitspielers nehmen.
        // Dieselbe Art Liste hat jeder, und nichts daran ist geheim.
        if (list.Count == 0 && Environment.TickCount64 - Rules.IntroEndedAt > 4000) Borrow(me);

        bool missing = false;
        foreach (var e in list)
        {
            if (e.Live) continue;
            missing = true;
            if (e.Line == null) FromPlan(ship, e);
        }
        Differs = missing || foreign.Count > 0;
    }

    private static void Borrow(PlayerControl me)
    {
        foreach (var p in Engine.Everyone)
        {
            if (!PassState.Alive(p) || p.PlayerId == me.PlayerId || p.Data == null || p.Data.Tasks == null || p.Data.Tasks.Count == 0) continue;
            foreach (var info in p.Data.Tasks)
                if (info != null) list.Add(new Entry { Id = info.Id, Type = info.TypeId });
            return;
        }
    }

    /// <summary>Nie gesehene Aufgabe: Text und Ort aus der Vorlage der Karte.</summary>
    private static void FromPlan(ShipStatus ship, Entry e)
    {
        e.Line = "";
        var plan = ship.GetTaskById(e.Type);
        if (!PassState.Alive(plan)) return;
        e.Line = LineOf(plan);
        Locate(e, plan);
    }

    private static string LineOf(NormalPlayerTask t)
    {
        var sb = new Il2CppSystem.Text.StringBuilder();
        t.AppendTaskText(sb);
        return sb.ToString().Trim('\r', '\n');
    }

    private static void Locate(Entry e, NormalPlayerTask t)
    {
        try
        {
            var places = t.Locations;
            if (places == null || places.Count == 0) return;
            e.Places.Clear();
            for (int i = 0; i < places.Count; i++) e.Places.Add(places[i]);
        }
        catch { }                                                   // eine Vorlage ohne Konsolen hat keinen Kartenpunkt
    }

    /// <summary>Anzahl für den Reiter und die Rollenzeile, falls die echte Zuteilung geleert wurde.</summary>
    internal static (int done, int total) Count()
    {
        int done = 0;
        foreach (var e in list) if (e.Done) done++;
        return (done, list.Count);
    }

    /// <summary>Aufgabenteil der öffentlichen Liste: die zugeteilten Zeilen, danach alles, was keine Aufgabe ist
    /// (Sabotagen).</summary>
    internal static string Rebuild(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var e in list) if (!string.IsNullOrEmpty(e.Line)) sb.Append(e.Line).Append('\n');
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length > 0 && !foreign.Contains(line) && !present.Contains(line)) sb.Append(line).Append('\n');
        }
        return sb.ToString();
    }

    // ---- Aufgabenpunkte der Karte -----------------------------------------------------------------------------------

    private static readonly List<SpriteRenderer> marks = new();

    /// <summary>Gelbe Aufgabenpunkte der Karte passend zur öffentlichen Liste. Die roten der Sabotagen bleiben.</summary>
    internal static void Marks(MapBehaviour map)
    {
        if (!Differs) return;
        var overlay = map.taskOverlay;
        if (!PassState.Alive(overlay) || !overlay.gameObject.activeInHierarchy) return;
        var pool = overlay.icons;
        if (!PassState.Alive(pool)) SelfCheck.Gap("MapTaskOverlay.icons");
        var shown = pool.activeChildren;
        for (int i = 0; shown != null && i < shown.Count; i++)
        {
            var icon = PassState.Alive(shown[i]) ? shown[i].TryCast<PooledMapIcon>() : null;
            if (icon == null || !PassState.Alive(icon.rend)) continue;
            var c = icon.rend.color;
            if (c.g > 0.3f) Trees.Hide(icon.gameObject);            // gelb = Aufgabe, rot = Sabotage
        }
        var prefab = PassState.Alive(pool.Prefab) ? pool.Prefab.TryCast<PooledMapIcon>() : null;
        if (prefab == null) SelfCheck.Gap("ObjectPoolBehavior.Prefab");
        float scale = ShipStatus.Instance.MapScale;
        int used = 0;
        foreach (var e in list)
        {
            if (e.Done) continue;
            foreach (var at in e.Places)
            {
                if (used == marks.Count) marks.Add(NewMark(prefab, pool.transform));
                var r = marks[used];
                if (!PassState.Alive(r)) { marks[used] = r = NewMark(prefab, pool.transform); }
                used++;
                var t = r.transform;
                t.localPosition = new Vector3(at.x / scale, at.y / scale, -1f);
                t.localScale = Vector3.one * prefab.NormalSize;
                PassState.Show(r);
            }
        }
    }

    private static SpriteRenderer NewMark(PooledMapIcon prefab, Transform parent)
    {
        var go = new GameObject("SmokescreenTaskMark") { layer = prefab.gameObject.layer };
        go.transform.SetParent(parent, false);
        var r = go.AddComponent<SpriteRenderer>();
        var from = prefab.rend;
        r.sprite = from.sprite;
        r.sharedMaterial = from.sharedMaterial;
        r.sortingLayerID = from.sortingLayerID;
        r.sortingOrder = from.sortingOrder;
        r.color = Color.yellow;
        PassState.Park(r);
        return r;
    }
}
