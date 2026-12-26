// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Zwillinge: Kopien von Texten, die öffentlich anders aussehen müssen (Name, Rollenzeile,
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

    private static GameObject root;
    private static int rootScene = -1;
    private static readonly Dictionary<IntPtr, TextTwin> texts = new();
    private static readonly List<IntPtr> dead = new();
    internal static int Count => texts.Count;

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
        texts.Clear();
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
    /// <paramref name="rgb"/> zeigen (Alpha folgt dem Original, außer <paramref name="alpha"/> ist gesetzt). Gleicht der
    /// echte Text schon, passiert nichts.</summary>
    internal static void Text(TMP_Text original, string publicText, Color rgb, int frame, string realText = null, bool evenIfHidden = false, float alpha = -1f)
    {
        bool visible = Visible(original);
        if (!visible && !evenIfHidden) return;
        if (!visible) realText = "";
        realText ??= Texts.Of(original);
        var color = Texts.ColorOf(original);
        if (alpha >= 0f) color.a = alpha;       // eigener Wert: immer die Kopie zeigen, auch bei gleichem Text
        else if (realText == publicText && Same(color, rgb)) return;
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

    /// <summary>Die Kopie dieses Bildes an eine eigene Stelle setzen; im nächsten Bild folgt sie wieder dem Original.</summary>
    internal static void Place(TMP_Text original, int frame, Vector3 pos, Vector3 scale)
    {
        if (CopyOf(original, frame) is null) return;
        var twin = texts[original.Pointer];
        twin.Copy.SetPos(pos);
        twin.Copy.SetScale(scale);
        twin.Placed = false;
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
}
