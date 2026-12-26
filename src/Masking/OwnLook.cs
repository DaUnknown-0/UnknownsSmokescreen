// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Die eigene Figur in ihrem gewöhnlichen Aussehen. Manche Rollen verändern sie so, wie es kein Crewmate kann: der
// unsichtbare Ninja sieht sich selbst als blassen Schatten ohne Hut und Namen, Morphling, Werewolf und andere
// tragen ein fremdes Aussehen. Öffentlich steht dort die Figur, wie sie sonst aussieht (Körperfarbe, Hut, Skin,
// Visor, Name, Größe).
//
// Das gewöhnliche Aussehen wird abgeschaut, solange die Figur es trägt: zu jedem Körperbild (Laufbild, Blickrichtung)
// merkt sich die Klasse, welche Sprites wo daneben liegen. Ist die Figur verändert, zeichnet der öffentliche
// Durchgang zum aktuellen Körperbild diese Teile über eigene Renderer, die sonst abgeschaltet sind. Die Figur des
// Spiels wird nie geändert. Das Pet daneben: OwnPet.cs.
//
// Nicht betroffen: Veränderungen, die alle treffen (Camouflager, Pilzsabotage, Spielmodi).
using System;
using System.Collections.Generic;
using HarmonyLib;
using TheOtherRoles;
using TMPro;
using UnityEngine;
using static TheOtherRoles.TheOtherRoles;

namespace UnknownsSmokescreen.Masking;

internal static class OwnLook
{
    internal struct Part
    {
        public Sprite Sprite;
        public Vector3 Offset, Scale;
        public Quaternion Rot;
        public bool FlipX, FlipY;
        public Color Tint;
        public Material Mat;
        public int Layer, SortLayer, Order;
        public SpriteMaskInteraction Mask;
    }

    private sealed class Pose { public Sprite Key; public Part[] Parts; public int Frame; }

    private const int RefreshFrames = 60, Prepared = 14;

    private static readonly Dictionary<(IntPtr sprite, bool flip), Pose> poses = new();
    private static readonly Dictionary<IntPtr, (Material copy, IntPtr source, Color body)> materials = new();
    private static readonly Dictionary<IntPtr, (Vector3 offset, Vector3 scale)> textSpots = new();
    private static readonly List<SpriteRenderer> stage = new();
    private static readonly List<Part> scratch = new();
    private static readonly List<Func<bool>> shapeRoles = new();
    private static bool rolesResolved;
    private static GameObject stageRoot;
    private static Pose last;
    private static string badge;                 // Farbname unter der Figur, wenn das Spiel ihn zeigt
    private static Color badgeColor;
    private static Vector3 root;
    private static IntPtr lookHat, lightOf, lightRenderer;
    private static int lookColor = -1, lookFrame;
    private static bool lookDefault;

    /// <summary>In diesem Bild ist die eigene Figur auf eine Weise verändert, die nur ihre Rolle kann.</summary>
    internal static bool Private { get; private set; }
    internal static string Name { get; private set; } = "";

    /// <summary>Körperfarbe des gewöhnlichen Aussehens.</summary>
    internal static Color Suit { get; private set; } = Color.grey;

    internal static void Reset()
    {
        poses.Clear();
        textSpots.Clear();
        foreach (var m in materials.Values) if (PassState.Alive(m.copy)) UnityEngine.Object.Destroy(m.copy);
        materials.Clear();
        stage.Clear();
        if (PassState.Alive(stageRoot)) UnityEngine.Object.Destroy(stageRoot);
        stageRoot = null;
        last = null;
        badge = null;
        Private = false;
        lookHat = lightOf = lightRenderer = IntPtr.Zero;
        lookColor = -1;
        OwnPet.Reset();
    }

    // ---- Zustand ------------------------------------------------------------------------------------------------

    private static void ResolveRoles()
    {
        if (rolesResolved) return;
        rolesResolved = true;
        void Add(string type, string method)
        {
            var m = AccessTools.Method(ModTypes.Find(type), method, Type.EmptyTypes);
            if (m == null || !m.IsStatic || m.ReturnType != typeof(bool)) return;   // Mod nicht da oder ohne diese Rolle
            try { shapeRoles.Add((Func<bool>)m.CreateDelegate(typeof(Func<bool>))); } catch { }
        }
        Add("UnknownsCollection.Werewolf", "IsLocalWerewolf");
        Add("UnknownsCollection.Hunter", "IsLocalHunter");             // sein Kostüm sieht die Crew, der Stream nennt ihn trotzdem nicht
        Add("UnknownsCollection.Copycat", "IsLocalCopycat");
        Add("UnknownsCollection.Skinwalker", "IsLocalSkinwalker");
        Add("UnknownsCollection.Scout", "IsLocalScout");
        Add("UnknownsCollection.Shade", "IsLocalShade");
        Add("UnknownsHalloween.Xenomorph", "IsLocalXenomorph");
    }

    private static bool Is(PlayerControl p, PlayerControl me) => PassState.Alive(p) && p.PlayerId == me.PlayerId;

    /// <summary>Hat der lokale Spieler eine Rolle, die ihr Aussehen ändern kann?</summary>
    private static bool ShapeRole(PlayerControl me)
    {
        if (Is(Ninja.ninja, me) || Is(Morphling.morphling, me)) return true;
        ResolveRoles();
        foreach (var f in shapeRoles) { try { if (f()) return true; } catch { return true; } }
        return false;
    }

    private static bool EveryoneDisguised => Camouflager.camouflageTimer > 0f || Helpers.MushroomSabotageActive();

    /// <summary>Trägt die Figur Körperfarbe und Hut ihres Standard-Aussehens?</summary>
    private static bool WearsDefault(CosmeticsLayer c, NetworkedPlayerInfo.PlayerOutfit outfit, int frame)
    {
        int color = c.ColorId;
        IntPtr hat = PassState.Alive(c.hat) ? Native.Ptr(c.hat.Hat) : IntPtr.Zero;
        if (color == lookColor && hat == lookHat && frame - lookFrame < 30) return lookDefault;
        lookColor = color; lookHat = hat; lookFrame = frame;
        string id = hat != IntPtr.Zero ? c.hat.Hat.ProductId : "", want = outfit.HatId ?? "";
        lookDefault = color == outfit.ColorId && (id == want || (Empty(id) && Empty(want)));
        return lookDefault;
    }

    private static bool Empty(string hat) => string.IsNullOrEmpty(hat) || hat == "hat_NoHat" || hat == "missing";

    /// <summary>Am Anfang des Durchgangs: Ist die eigene Figur verändert?</summary>
    internal static void Look(PlayerControl me, bool dead, int frame)
    {
        Private = false;
        var cosmetics = me.cosmetics;
        if (dead || !PassState.Alive(cosmetics) || PassState.Alive(MeetingHud.Instance)) return;
        var body = cosmetics.currentBodySprite?.BodySprite;
        var outfit = me.Data.DefaultOutfit;
        if (!PassState.Alive(body) || outfit == null) return;
        root = me.Pos();
        if (outfit.ColorId >= 0 && outfit.ColorId < Palette.PlayerColors.Length) Suit = Palette.PlayerColors[outfit.ColorId];
        if (!me.Visible) return;                                        // im Lüftungsschacht, von einem Effekt versteckt
        bool faded = body.Tint().a < 0.95f;
        bool other = !EveryoneDisguised && !WearsDefault(cosmetics, outfit, frame) && ShapeRole(me);
        Private = faded || other || (Ninja.isInvisble && Is(Ninja.ninja, me));
        if (Private) Name = outfit.PlayerName ?? "";
    }

    // ---- Texte --------------------------------------------------------------------------------------------------

    /// <summary>Text an der Figur an seine gewöhnliche Stelle setzen (die Figur kann gerade größer sein).</summary>
    internal static void Place(TMP_Text text, int frame)
    {
        if (textSpots.TryGetValue(text.Pointer, out var spot)) Twins.Place(text, frame, root + spot.offset, spot.scale);
    }

    private static void NoteText(TMP_Text t)
    {
        if (PassState.Alive(t)) textSpots[t.Pointer] = (t.Pos() - root, t.transform.WorldScale());
    }

    // ---- Abschauen und Zeigen -------------------------------------------------------------------------------------

    /// <summary>Am Ende der Regeln (alles Private ist schon versteckt).</summary>
    internal static void Apply(PlayerControl me, TMP_Text info, int frame)
    {
        var cosmetics = me.cosmetics;
        var body = PassState.Alive(cosmetics) ? cosmetics.currentBodySprite?.BodySprite : null;
        if (Private) { Show(me, cosmetics, body, frame); return; }
        if (!PassState.Alive(body) || me.Data.IsDead || PassState.Alive(MeetingHud.Instance) || !me.Visible || EveryoneDisguised) return;
        int part = 0;
        bool mayChange = ShapeRole(me);
        OwnPet.Normal(me, cosmetics, lookDefault && mayChange, ref part);
        if (mayChange && stage.Count < Prepared) Stage(stage.Count);     // je Bild einen, statt alle beim Verwandeln
        var sprite = body.sprite;
        if (!PassState.Alive(sprite)) return;
        var key = (sprite.Pointer, body.FlipX());
        if (poses.TryGetValue(key, out var pose)) { last = pose; if (frame - pose.Frame < RefreshFrames) return; }
        if (!lookDefault) return;
        if (pose == null)
        {
            if (poses.Count > 512) poses.Clear();
            poses[key] = pose = new Pose { Key = sprite };
        }
        scratch.Clear();
        if (Read(body, root, out var first)) scratch.Add(first);
        foreach (var r in Trees.Of(cosmetics.gameObject))
            if (r.Pointer != body.Pointer && Native.Ptr(r) != IntPtr.Zero && r.IsEnabled() && r.IsInScene() && !PassState.IsHidden(r)
                && r.TryCast<SpriteRenderer>() is SpriteRenderer sr && !OfPet(cosmetics, sr) && Read(sr, root, out var more)) scratch.Add(more);
        pose.Parts = scratch.ToArray();
        pose.Frame = frame;
        last = pose;
        NoteText(cosmetics.nameText);
        NoteText(info);
        var label = cosmetics.colorBlindText;
        badge = PassState.Alive(label) && Twins.Visible(label) ? Texts.Of(label) : null;
        if (badge != null) { badgeColor = Texts.ColorOf(label); NoteText(label); }
    }

    private static bool OfPet(CosmeticsLayer c, Renderer r) => PassState.Alive(c.currentPet) && r.transform.IsChildOf(c.currentPet.transform);

    private static readonly int OutlineId = Shader.PropertyToID("_Outline");

    /// <summary>Was der Renderer gerade zeigt, gemessen von <paramref name="from"/> aus.</summary>
    internal static bool Read(SpriteRenderer r, Vector3 from, out Part part)
    {
        part = default;
        var tint = r.Tint();
        if (!r.IsEnabled() || !r.HasSprite() || tint.a < 0.02f) return false;
        part = new Part
        {
            Sprite = r.sprite, Offset = r.Pos() - from, Scale = r.transform.WorldScale(), Rot = r.Rot(), FlipX = r.FlipX(), FlipY = r.FlipY(), Tint = tint,
            Mat = CopyOf(r), Layer = r.gameObject.layer, SortLayer = r.sortingLayerID, Order = r.sortingOrder, Mask = r.maskInteraction,
        };
        return true;
    }

    private static Material CopyOf(SpriteRenderer r)
    {
        var src = r.sharedMaterial;
        if (!PassState.Alive(src)) return null;
        Color body = src.Has(PlayerMaterial.BodyColor) ? src.Col(PlayerMaterial.BodyColor) : default;
        if (materials.TryGetValue(r.Pointer, out var known) && known.source == src.Pointer && known.body == body && PassState.Alive(known.copy)) return known.copy;
        // Die alte Kopie bleibt an früher gemerkten Körperbildern hängen; die werden binnen einer Sekunde Laufzeit neu gemerkt.
        var copy = new Material(src) { hideFlags = HideFlags.HideAndDontSave };
        if (copy.Has(OutlineId)) copy.SetNum(OutlineId, 0f);
        materials[r.Pointer] = (copy, src.Pointer, body);
        return copy;
    }

    private static void Show(PlayerControl me, CosmeticsLayer cosmetics, SpriteRenderer body, int frame)
    {
        // Alles an der Figur aus, außer ihrem Licht (die Schattenkamera zeichnet es mit).
        IntPtr light = LightRenderer(me);
        bool keepPet = OwnPet.Keep(cosmetics, me.Data.DefaultOutfit);
        foreach (var r in Trees.Of(me.gameObject)) if (r.Pointer != light && !(keepPet && OfPet(cosmetics, r))) PassState.Hide(r);
        if (!keepPet && PassState.Alive(cosmetics.currentPet)) Trees.Hide(cosmetics.currentPet.gameObject);

        Pose pose = null;
        var sprite = body.sprite;
        bool flip = body.FlipX();
        if (PassState.Alive(sprite) && !poses.TryGetValue((sprite.Pointer, flip), out pose)) poses.TryGetValue((sprite.Pointer, !flip), out pose);
        pose ??= last;
        if (pose?.Parts == null) SelfCheck.Gap("eigenes Aussehen noch nicht gemerkt");

        bool grey = EveryoneDisguised;                                  // alle grau und ohne Hut: dann auch die eigene Figur
        int n = grey ? Math.Min(1, pose.Parts.Length) : pose.Parts.Length;
        for (int i = 0; i < n; i++)
        {
            var r = Put(i, ref pose.Parts[i], root);
            if (grey) PlayerMaterial.SetColors(6, r);                   // legt ein eigenes Material an, die gemerkte Kopie bleibt
        }
        if (!grey && !keepPet) OwnPet.Private(me, cosmetics, ref n);
        if (badge != null && !grey && PassState.Alive(cosmetics.colorBlindText))
        {
            Twins.Text(cosmetics.colorBlindText, badge, badgeColor, frame, null, true, 1f);
            Place(cosmetics.colorBlindText, frame);
        }
    }

    /// <summary>Ein gemerktes Teil über den eigenen Renderer Nummer <paramref name="i"/> zeigen.</summary>
    internal static SpriteRenderer Put(int i, ref Part p, Vector3 from)
    {
        var r = Stage(i);
        r.sprite = p.Sprite;
        r.SetPos(from + p.Offset);
        r.SetRot(p.Rot);
        r.SetScale(p.Scale);
        r.SetFlipX(p.FlipX);
        r.SetFlipY(p.FlipY);
        r.SetTint(p.Tint);
        r.gameObject.layer = p.Layer;
        r.sortingLayerID = p.SortLayer;
        r.sortingOrder = p.Order;
        r.maskInteraction = p.Mask;
        r.sharedMaterial = p.Mat;
        PassState.SwitchOn(r);
        return r;
    }

    /// <summary>Eigener Renderer Nummer <paramref name="i"/>, außerhalb des Durchgangs abgeschaltet.</summary>
    private static SpriteRenderer Stage(int i)
    {
        if (!PassState.Alive(stageRoot)) { stage.Clear(); stageRoot = new GameObject("SmokescreenOwnLook"); }
        while (stage.Count <= i)
        {
            var go = new GameObject("SmokescreenOwnLookPart");
            go.transform.SetParent(stageRoot.transform, false);
            var r = go.AddComponent<SpriteRenderer>();
            r.enabled = false;
            stage.Add(r);
        }
        return stage[i];
    }

    private static IntPtr LightRenderer(PlayerControl me)
    {
        var light = me.lightSource;
        var child = PassState.Alive(light) ? light.lightChild : null;
        if (!PassState.Alive(child)) return IntPtr.Zero;
        if (lightOf != child.Pointer) { lightOf = child.Pointer; lightRenderer = Native.Ptr(child.GetComponent<Renderer>()); }
        return lightRenderer;
    }
}
