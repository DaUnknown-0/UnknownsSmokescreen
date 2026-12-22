// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Zwillinge: Kopien von Texten und Bildern, die öffentlich anders aussehen müssen (Name, Rollenzeile,
// Taskliste, Intro). Ein Zwilling liegt unter einer eigenen Wurzel (nicht unter dem Original, damit
// FindChild/GetComponentsInChildren anderer Mods ihn nicht finden), wird nur im öffentlichen Durchgang
// gezeichnet und folgt dem Original in Lage, Größe und Alpha. Sein Text wird nur gesetzt, wenn sich der
// öffentliche Text ändert, also höchstens einmal je Bild und meist gar nicht.
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class Twins
{
    private sealed class TextTwin
    {
        public TMP_Text Original;
        public TextMeshPro Copy;
        public Renderer CopyRenderer;
        public string Text;
        public GameObject OriginalGo, CopyGo;
        public Vector3 Pos, Scale;
        public Quaternion Rot;
        public bool Placed;
        public Color32 Rgb;
        public int UsedFrame;
    }

    private sealed class SpriteTwin
    {
        public SpriteRenderer Original;
        public SpriteRenderer Copy;
        public int UsedFrame;
    }

    private static GameObject root;
    private static int rootScene = -1;
    private static readonly Dictionary<IntPtr, TextTwin> texts = new();
    private static readonly Dictionary<IntPtr, SpriteTwin> sprites = new();
    private static readonly List<IntPtr> dead = new();
    internal static int Count => texts.Count + sprites.Count;

    private static Transform Root()
    {
        int scene = Engine.SceneHandle;
        if (!PassState.Alive(root) || rootScene != scene)
        {
            Clear();
            root = new GameObject("SmokescreenPublicTwins");
            rootScene = scene;
        }
        return root.transform;
    }

    internal static void Clear()
    {
        foreach (var t in texts.Values) if (PassState.Alive(t.Copy)) UnityEngine.Object.Destroy(t.Copy.gameObject);
        foreach (var s in sprites.Values) if (PassState.Alive(s.Copy)) UnityEngine.Object.Destroy(s.Copy.gameObject);
        texts.Clear();
        sprites.Clear();
        if (PassState.Alive(root)) UnityEngine.Object.Destroy(root);
        root = null;
    }

    /// <summary>Gibt Zwillinge frei, deren Original zerstört ist oder die lange nicht gebraucht wurden.</summary>
    internal static void Sweep(int frame)
    {
        dead.Clear();
        foreach (var kv in texts)
            if (!PassState.Alive(kv.Value.Original) || !PassState.Alive(kv.Value.Copy) || frame - kv.Value.UsedFrame > 600) dead.Add(kv.Key);
        foreach (var k in dead)
        {
            var t = texts[k];
            if (PassState.Alive(t.Copy)) UnityEngine.Object.Destroy(t.Copy.gameObject);
            texts.Remove(k);
        }
        dead.Clear();
        foreach (var kv in sprites)
            if (!PassState.Alive(kv.Value.Original) || !PassState.Alive(kv.Value.Copy) || frame - kv.Value.UsedFrame > 600) dead.Add(kv.Key);
        foreach (var k in dead)
        {
            var s = sprites[k];
            if (PassState.Alive(s.Copy)) UnityEngine.Object.Destroy(s.Copy.gameObject);
            sprites.Remove(k);
        }
    }

    private static void Follow(Transform from, Transform to)
    {
        to.SetPos(from.Pos());
        to.SetRot(from.Rot());
        to.SetScale(from.WorldScale());
    }

    // Der Zwilling liegt unter einer eigenen Wurzel im Nullpunkt; außer hier bewegt ihn niemand.
    private static void Follow(TextTwin twin)
    {
        var from = twin.Original;
        Vector3 pos = from.Pos(), scale = from.transform.WorldScale();
        Quaternion rot = from.Rot();
        if (twin.Placed && pos.x == twin.Pos.x && pos.y == twin.Pos.y && pos.z == twin.Pos.z && scale.x == twin.Scale.x && scale.y == twin.Scale.y
            && scale.z == twin.Scale.z && rot.x == twin.Rot.x && rot.y == twin.Rot.y && rot.z == twin.Rot.z && rot.w == twin.Rot.w) return;
        twin.Pos = pos; twin.Scale = scale; twin.Rot = rot; twin.Placed = true;
        twin.Copy.SetPos(pos);
        twin.Copy.SetRot(rot);
        twin.Copy.SetScale(scale);
    }

    private static readonly Dictionary<IntPtr, Renderer> renderers = new();
    internal static Renderer RendererOf(Component c)
    {
        if (renderers.TryGetValue(c.Pointer, out var r) && PassState.Alive(r)) return r;
        if (renderers.Count > 4096) renderers.Clear();
        r = c.GetComponent<Renderer>();
        renderers[c.Pointer] = r;
        return r;
    }

    /// <summary>Ist der Text im echten Bild überhaupt zu sehen?</summary>
    internal static bool Visible(TMP_Text t)
    {
        if (!PassState.Alive(t) || !t.IsLive()) return false;
        return PassState.IsDrawn(RendererOf(t));
    }

    /// <summary>Öffentlich soll <paramref name="original"/> den Text <paramref name="publicText"/> in
    /// <paramref name="rgb"/> zeigen (Alpha folgt dem Original). Gleicht der echte Text schon, passiert nichts.</summary>
    internal static void Text(TMP_Text original, string publicText, Color rgb, int frame, string realText = null, bool evenIfHidden = false)
    {
        bool visible = Visible(original);
        if (!visible && !evenIfHidden) return;
        if (!visible) realText = "";
        realText ??= Texts.Of(original);
        var color = Texts.ColorOf(original);
        if (realText == publicText && Same(color, rgb)) return;
        bool found = texts.TryGetValue(original.Pointer, out var twin) && PassState.Alive(twin.Copy);
        // Original samt Untermeshes (Ersatzschriften, z. B. Herz) im öffentlichen Durchgang aus
        if (visible) Trees.Hide(found ? twin.OriginalGo : original.gameObject);
        if (publicText.Length == 0) return;

        if (!found)
        {
            twin = Create(original);
            if (twin == null) return;
            texts[original.Pointer] = twin;
        }
        twin.UsedFrame = frame;
        Follow(twin);
        Color32 want = new Color(rgb.r, rgb.g, rgb.b, color.a);
        if (twin.Text != publicText || !twin.Rgb.Equals(want))
        {
            twin.Text = publicText;
            twin.Rgb = want;
            twin.Copy.text = publicText;
            twin.Copy.color = want;
            twin.Copy.ForceMeshUpdate(false, false);
        }
        PassState.Show(twin.CopyRenderer);
        foreach (var r in Trees.Of(twin.CopyGo)) if (r.Pointer != twin.CopyRenderer.Pointer) PassState.Show(r);
    }

    /// <summary>Die öffentliche Kopie zu <paramref name="original"/>, wenn in diesem Bild eine gezeigt wird.</summary>
    internal static TMP_Text CopyOf(TMP_Text original, int frame)
    {
        if (!PassState.Alive(original)) return null;
        return texts.TryGetValue(original.Pointer, out var twin) && twin.UsedFrame == frame && PassState.Alive(twin.Copy) ? twin.Copy : null;
    }

    /// <summary>Die Kopie noch einmal an ihr Original setzen (nachdem der Durchgang dessen Lage verschoben hat).</summary>
    internal static void Refollow(TMP_Text original, int frame)
    {
        if (CopyOf(original, frame) is not null) Follow(texts[original.Pointer]);
    }

    private static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) < 0.004f && Mathf.Abs(a.g - b.g) < 0.004f && Mathf.Abs(a.b - b.b) < 0.004f;

    private static TextTwin Create(TMP_Text original)
    {
        try
        {
            var go = UnityEngine.Object.Instantiate(original.gameObject, Root(), true);
            go.name = "SmokescreenTwin";
            // nur der Text selbst und seine Untermeshes werden gebraucht, keine fremden Kinder
            var tr = go.transform;
            for (int i = tr.childCount - 1; i >= 0; i--)
            {
                var child = tr.GetChild(i).gameObject;
                if (child.GetComponent<TMP_SubMesh>() == null) UnityEngine.Object.Destroy(child);
            }
            var tmp = go.GetComponent<TextMeshPro>();
            if (tmp == null) { UnityEngine.Object.Destroy(go); return null; }
            // fremde Skripte auf der Kopie (z. B. Effekte, die Text oder Farbe setzen) abschalten
            foreach (var b in go.GetComponents<MonoBehaviour>())
                if (b != null && b.Pointer != tmp.Pointer) b.enabled = false;
            go.SetActive(true);
            tmp.enableVertexGradient = false;
            var twin = new TextTwin { Original = original, OriginalGo = original.gameObject, CopyGo = go, Copy = tmp, CopyRenderer = tmp.GetComponent<Renderer>(), Text = null };
            PassState.Park(twin.CopyRenderer);
            return twin;
        }
        catch (Exception e)
        {
            MaskLog.Warn("Textzwilling: " + e.Message);
            return null;
        }
    }

    /// <summary>Öffentlich soll <paramref name="original"/> in <paramref name="tint"/> erscheinen (Alpha folgt dem
    /// Original). Für Flächen, deren Farbe die Rolle zeigt (Intro-Balken).</summary>
    internal static void Sprite(SpriteRenderer original, Color tint, int frame)
    {
        if (!PassState.Alive(original) || !original.isVisible && !original.IsInScene()) return;
        if (!PassState.IsDrawn(original) || !original.gameObject.activeInHierarchy) return;
        if (!sprites.TryGetValue(original.Pointer, out var twin) || !PassState.Alive(twin.Copy))
        {
            try
            {
                var go = new GameObject("SmokescreenTwinSprite") { layer = original.gameObject.layer };
                go.transform.SetParent(Root(), false);
                var copy = go.AddComponent<SpriteRenderer>();
                copy.sharedMaterial = new Material(original.sharedMaterial);
                copy.sortingLayerID = original.sortingLayerID;
                copy.sortingOrder = original.sortingOrder;
                twin = new SpriteTwin { Original = original, Copy = copy };
                sprites[original.Pointer] = twin;
                PassState.Park(copy);
            }
            catch (Exception e) { MaskLog.Warn("Bildzwilling: " + e.Message); return; }
        }
        twin.UsedFrame = frame;
        var c = twin.Copy;
        c.sprite = original.sprite;
        c.drawMode = original.drawMode;
        if (original.drawMode != SpriteDrawMode.Simple) c.size = original.size;
        c.flipX = original.flipX; c.flipY = original.flipY;
        Follow(original.transform, c.transform);
        var oc = original.color;
        var mc = original.sharedMaterial != null && original.sharedMaterial.HasProperty(ColorId) ? original.sharedMaterial.GetColor(ColorId) : UnityEngine.Color.white;
        c.color = new Color(tint.r, tint.g, tint.b, oc.a * mc.a);
        if (c.sharedMaterial.HasProperty(ColorId)) c.sharedMaterial.SetColor(ColorId, UnityEngine.Color.white);
        PassState.Hide(original);
        PassState.Show(c);
    }

    private static readonly int ColorId = Shader.PropertyToID("_Color");
}
