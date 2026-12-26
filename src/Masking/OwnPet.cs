// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Das Pet neben der eigenen Figur, solange die Figur verwandelt oder unsichtbar ist (OwnLook). Das Spiel nimmt dem
// Ninja das Pet weg und gibt Morphling das des Opfers; öffentlich läuft das eigene weiter, sonst wäre schon sein
// Fehlen ein Hinweis.
//
// Vorher aufgenommen: zwei kurze Bänder (stehend und laufend) mit dem, was die Renderer des Pets zeigen. Damit spielt
// jedes Pet weiter, auch eines, das eine andere Mod selbst bewegt. Den Weg rechnet die Klasse nach: Abstand halten,
// nachlaufen, bei großem Abstand springen, wie PetBehaviour. Nach der Verwandlung bleibt das nachgestellte Pet, bis
// das echte an derselben Stelle ist.
//
// Aufgenommen wird nur bei Rollen, die ihr Aussehen ändern können. Behält die Figur trotz Verkleidung ihr Pet (Hunter),
// bleibt es das echte.
using System;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class OwnPet
{
    private sealed class Cel { public OwnLook.Part[] Parts = Array.Empty<OwnLook.Part>(); public int Count; public bool Flip; }

    private sealed class Tape
    {
        public readonly Cel[] Cels;
        public int Count, Next;
        public float At;
        public bool Rough;                          // nur Bilder aus dem Übergang
        public Tape(int n) { Cels = new Cel[n]; for (int i = 0; i < n; i++) Cels[i] = new Cel(); }
        public void Clear() { Count = Next = 0; At = 0f; Rough = false; }
    }

    private const float CelTime = 0.05f;
    private const float KeepAway = 0.2f, SnapSqr = 2f, Pull = 6f, WalkSqr = 0.01f;     // Werte des Spiels (Abstände zum Quadrat)
    private const float MeetSqr = 0.01f, FollowLimit = 30f;

    private static readonly Tape idle = new(60), walk = new(40);
    private static IntPtr own, foreign, judged;
    private static bool judgedOwn;
    private static SpriteRenderer judgedLook;
    private static Vector2 at, speed, toFeet;       // Ort, Tempo, Abstand des Trefferkreises vom Ursprung
    private static float depth, noted, stepped, clock, since, turned;
    private static bool left, walking, seen, following;

    internal static void Reset()
    {
        idle.Clear();
        walk.Clear();
        own = foreign = judged = IntPtr.Zero;
        judgedLook = null;
        seen = following = false;
        noted = stepped = 0f;
    }

    /// <summary>Gewöhnlicher Zustand: aufnehmen, oder nach einer Verwandlung noch das nachgestellte Pet zeigen.</summary>
    internal static void Normal(PlayerControl me, CosmeticsLayer c, bool record, ref int part)
    {
        var pet = c.currentPet;
        bool there = PassState.Alive(pet) && pet.IsInScene();
        float now = Time.time;
        if (following)
        {
            bool mine = there && (pet.Pointer == own || pet.Pointer != foreign || now - since > 3f);
            if (now - stepped > 0.5f || now - since > FollowLimit
                || (mine && ((Vector2)pet.Pos() - at).sqrMagnitude < MeetSqr)) following = seen = false;
            else
            {
                if (there) Trees.Hide(pet.gameObject);
                Draw(me, now, ref part);
                return;
            }
        }
        if (!there) { seen = false; return; }
        if (record) Note(pet, now);
    }

    /// <summary>Verkleidet, aber mit dem eigenen, unveränderten Pet? Dann bleibt es stehen, wo es ist.</summary>
    internal static bool Keep(CosmeticsLayer c, NetworkedPlayerInfo.PlayerOutfit outfit)
    {
        var pet = c.currentPet;
        if (!PassState.Alive(pet) || c.ColorId != outfit.ColorId) return false;
        if (pet.Pointer != judged)
        {
            judged = pet.Pointer;
            var data = pet.Data;
            judgedOwn = PassState.Alive(data) && data.ProductId == outfit.PetId;
            judgedLook = judgedOwn && pet.renderers is { Length: > 0 } list ? list[0] : null;
        }
        if (!judgedOwn || !PassState.Alive(judgedLook) || judgedLook.Tint().a < 0.95f) return false;
        following = seen = false;
        return true;
    }

    /// <summary>Verwandelt: Das Pet, das das Spiel gerade zeigt, ist schon versteckt.</summary>
    internal static void Private(PlayerControl me, CosmeticsLayer c, ref int part)
    {
        float now = Time.time;
        foreign = PassState.Alive(c.currentPet) ? c.currentPet.Pointer : IntPtr.Zero;
        since = now;
        if (idle.Count + walk.Count == 0) return;                       // kein Pet, oder die Runde hat gerade erst begonnen
        if (now - stepped > 0.5f) { at = me.TruePos() - toFeet; speed = Vector2.zero; walking = false; stepped = now; }
        following = true;
        Draw(me, now, ref part);
    }

    private static void Note(PetBehaviour pet, float now)
    {
        Vector3 p = pet.Pos();
        Vector2 here = p;
        float dt = now - noted;
        if (seen && pet.Pointer == own && dt < 0.0001f) return;
        if (pet.Pointer != own) { own = pet.Pointer; seen = false; toFeet = pet.GetTruePosition() - here; }
        speed = seen && dt < 0.5f ? (here - at) / dt : Vector2.zero;
        at = here;
        depth = p.z - p.y / 1000f;
        noted = stepped = now;
        seen = true;
        bool moving = speed.sqrMagnitude > WalkSqr;
        if (moving != walking) { walking = moving; turned = now; }
        var tape = walking ? walk : idle;
        if (now - tape.At < CelTime * 0.9f) return;
        // Kurz nach dem Loslaufen oder Anhalten zeigt manches Pet noch das alte Bild (eine Fledermaus landet erst).
        // Solche Bilder nur, solange es keine besseren gibt.
        bool settled = now - turned > (walking ? 0.15f : 0.8f);
        if (settled && tape.Rough) tape.Clear();
        if (!settled) { if (tape.Count > 0 && !tape.Rough) return; tape.Rough = true; }
        tape.At = now;
        var cel = tape.Cels[tape.Next];
        cel.Count = 0;
        foreach (var r in Trees.Of(pet.gameObject))
        {
            if (Native.Ptr(r) == IntPtr.Zero || !r.IsEnabled() || !r.IsInScene() || PassState.IsHidden(r) || r.TryCast<SpriteRenderer>() is not SpriteRenderer sr) continue;
            if (!OwnLook.Read(sr, p, out var part)) continue;
            if (cel.Count == cel.Parts.Length) Array.Resize(ref cel.Parts, cel.Count + 2);
            if (cel.Count == 0) cel.Flip = part.FlipX;
            cel.Parts[cel.Count++] = part;
        }
        if (cel.Count == 0) return;
        left = cel.Flip;
        tape.Next = (tape.Next + 1) % tape.Cels.Length;
        if (tape.Count < tape.Cels.Length) tape.Count++;
    }

    private static void Step(PlayerControl me, float dt)
    {
        Vector2 way = me.TruePos() - (at + toFeet);
        float far = way.sqrMagnitude;
        if (far > SnapSqr) { at += way; speed = Vector2.zero; return; }
        float ease = Mathf.Pow(0.8f, dt / 0.02f);
        speed = far > KeepAway ? speed * ease + way * (Pull * (1f - ease)) : speed * Mathf.Pow(0.7f, dt / 0.02f);
        at += speed * dt;
    }

    private static void Draw(PlayerControl me, float now, ref int part)
    {
        float dt = now - stepped;
        stepped = now;
        for (; dt > 0f; dt -= 0.05f) Step(me, Math.Min(dt, 0.05f));
        bool moving = speed.sqrMagnitude > WalkSqr;
        if (moving != walking) { walking = moving; clock = now; }
        if (speed.x < -0.1f) left = true; else if (speed.x > 0.1f) left = false;

        var tape = walking && walk.Count > 0 || idle.Count == 0 ? walk : idle;
        int first = tape.Count < tape.Cels.Length ? 0 : tape.Next;
        var cel = tape.Cels[(first + Math.Max(0, (int)((now - clock) / CelTime)) % tape.Count) % tape.Cels.Length];
        var root = new Vector3(at.x, at.y, at.y / 1000f + depth);
        for (int i = 0; i < cel.Count; i++)
        {
            if (!PassState.Alive(cel.Parts[i].Sprite)) continue;
            var r = OwnLook.Put(part++, ref cel.Parts[i], root);
            if (cel.Flip != left) r.SetFlipX(!cel.Parts[i].FlipX);
        }
    }
}
