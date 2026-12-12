// Unknown's Smokescreen - Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Knopf "Smokescreen..." im Optionsmenü des Spiels (Hauptmenü, Lobby, Esc-Menü), eine Kopie des
// Streamer-Modus-Schalters. Er schließt die Optionen und öffnet das Einstellungsmenü. Platziert wird erst,
// wenn das Optionsmenü seine Öffnungsanimation beendet hat (stabile Skalierung), direkt unter der Reiterzeile.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace UnknownsSmokescreen;

[HarmonyPatch(typeof(OptionsMenuBehaviour), nameof(OptionsMenuBehaviour.Start))]
internal static class OptionsMenuButton
{
    private static readonly Color Normal = new(0.62f, 0.66f, 0.72f), Hover = new(0.45f, 0.48f, 0.53f);

    private sealed class Pending
    {
        public OptionsMenuBehaviour Menu;
        public GameObject Button;
        public SpriteRenderer Background;
        public Transform Anchor;
        public float Scale = -1;
    }

    private static readonly List<Pending> pending = new();

    private static bool Alive(Object o) => !ReferenceEquals(o, null) && o.m_CachedPtr != IntPtr.Zero;

    /// <summary>Once per frame from the controller.</summary>
    internal static void Layout()
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var p = pending[i];
            if (!Alive(p.Button) || !Alive(p.Menu) || !Alive(p.Anchor)) { pending.RemoveAt(i); continue; }
            if (!p.Menu.gameObject.activeInHierarchy) continue;
            float scale = p.Menu.transform.lossyScale.y;
            bool stable = scale > 0.001f && Math.Abs(scale - p.Scale) < scale * 0.001f;
            p.Scale = scale;
            if (!stable) continue;
            try { Place(p); }
            catch (Exception e) { SmokescreenPlugin.Logger.LogWarning("Options button: " + e.Message); }
            pending.RemoveAt(i);
        }
    }

    private static void Place(Pending p)
    {
        var go = p.Button;
        var background = p.Background;
        var anchor = p.Anchor;
        var parent = go.transform.parent;
        var size = background.size;
        float height = size.y * 0.7f;
        background.size = new Vector2(size.x, height);
        var collider = go.GetComponent<BoxCollider2D>();
        if (Alive(collider)) collider.size = new Vector2(collider.size.x, collider.size.y * 0.7f);
        float tabsBottom = float.MaxValue;
        if (p.Menu.Tabs != null)
            foreach (var tab in p.Menu.Tabs)
            {
                if (!Alive(tab) || !tab.gameObject.activeInHierarchy) continue;
                foreach (var r in tab.GetComponentsInChildren<SpriteRenderer>())
                    if (r.enabled && r.gameObject.activeInHierarchy) tabsBottom = Math.Min(tabsBottom, r.bounds.min.y);
            }
        var local = anchor.localPosition;
        if (tabsBottom == float.MaxValue) local += new Vector3(0, 3.3f, 0);
        else
        {
            float bottom = parent.InverseTransformPoint(new Vector3(anchor.position.x, tabsBottom, anchor.position.z)).y;
            float own = height * go.transform.localScale.y;
            local = new Vector3(local.x, bottom - own * 0.75f, local.z);
        }
        go.transform.localPosition = local;
        go.SetActive(true);
    }

    public static void Postfix(OptionsMenuBehaviour __instance)
    {
        try
        {
            var anchor = __instance.StreamerModeButton;
            if (!Alive(anchor) || anchor.transform.parent.Find("SmokescreenMenuButton") != null) return;
            var copy = Object.Instantiate(anchor, anchor.transform.parent);
            var go = copy.gameObject;
            go.name = "SmokescreenMenuButton";
            foreach (var tr in go.GetComponentsInChildren<TextTranslatorTMP>(true)) Object.Destroy(tr);
            var text = copy.Text;
            var background = copy.Background;
            if (Alive(copy.Rollover)) Object.Destroy(copy.Rollover);
            Object.Destroy(copy);
            text.text = "Smokescreen...";
            background.color = Normal;
            text.color = Color.white;
            pending.Add(new Pending { Menu = __instance, Button = go, Background = background, Anchor = anchor.transform });
            var passive = go.GetComponent<PassiveButton>();
            passive.OnClick = new UnityEngine.UI.Button.ButtonClickedEvent();
            passive.OnClick.AddListener((Action)(() => { __instance.Close(); SmokescreenGui.Show(); }));
            passive.OnMouseOver = new UnityEvent();
            passive.OnMouseOut = new UnityEvent();
            passive.OnMouseOver.AddListener((Action)(() => background.color = Hover));
            passive.OnMouseOut.AddListener((Action)(() => background.color = Normal));
            go.SetActive(false);
        }
        catch (Exception e) { SmokescreenPlugin.Logger.LogWarning("Options button: " + e.Message); }
    }
}
