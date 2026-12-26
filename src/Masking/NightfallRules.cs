// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Die 3D-Sicht von Nightfall. Nightfall legt sein fertiges Bild als eine Fläche ("NightfallScreen") vor die
// Spielkamera; aus dieser Fläche lässt sich nichts mehr herausnehmen (Raubtiersicht und Krallen des Werewolf, Marken
// von Rollenpfeilen, private Gegenstände). Nightfall bietet deshalb auf Anfrage ein zweites Bild an, wie es ein
// Crewmate ohne Rolle sähe (AppDomain "Nightfall.PublicPicture", dort auch der Vertrag). Ist nichts zu verbergen,
// kommt ohne Mehrkosten das normale Bild zurück.
//
// Eine ältere Nightfall-Version bietet nichts an: dann zeigt der Stream die gewöhnliche Sicht von oben. Geht auch das
// nicht, ist das Bild ungültig und der Stream zeigt das Standbild.
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class NightfallRules
{
    private const string Key = "Nightfall.PublicPicture";
    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly Func<Renderer, bool> Hidden = r => PassState.IsHidden(r);

    private static readonly float[] Glove = new float[3];

    private static bool resolved;
    private static FieldInfo savedMask;              // NightfallView.savedCullingMask: Sichtmaske der Spielkamera ohne 3D-Sicht
    private static IntPtr quadOf;
    private static Material quadMat;

    /// <summary>Gesetzt: die Spielkamera zeichnet in diesem Durchgang die Welt von oben, mit dieser Sichtmaske.</summary>
    internal static int? WorldMask { get; private set; }

    /// <summary>Für Testläufe: wie die 3D-Sicht im letzten Durchgang behandelt wurde.</summary>
    internal static string LastWay = "aus";

    /// <summary>Nach allen anderen Regeln: sie bestimmen, was Nightfall weglassen muss.</summary>
    internal static void Apply(bool dead)
    {
        WorldMask = null;
        LastWay = "aus";
        var cam = Camera.main;
        if (!PassState.Alive(cam)) return;               // fehlt sie, meldet der Kamerastapel das Bild ungültig
        Transform quad = null;
        var kids = Children.Of(cam.transform);
        for (int i = 0; i < kids.Count; i++)
            if (kids.Name(i) == "NightfallScreen" && PassState.Alive(kids[i]) && kids[i].IsOn()) { quad = kids[i]; break; }
        if (quad == null) return;

        if (AppDomain.CurrentDomain.GetData(Key) is Func<float, float[], Func<Renderer, bool>, Texture> offer)
        {
            float[] glove = null;
            if (OwnLook.Private) { var suit = OwnLook.Suit; glove = Glove; glove[0] = suit.r; glove[1] = suit.g; glove[2] = suit.b; }
            var picture = offer(dead ? float.MaxValue : Vision.CrewRadius, glove, Hidden);
            if (!PassState.Alive(picture)) throw new InvalidOperationException("Nightfall ohne öffentliches Bild");
            if (quadOf != quad.Pointer || !PassState.Alive(quadMat))
            {
                quadOf = quad.Pointer;
                quadMat = quad.GetComponent<Renderer>().sharedMaterial;
            }
            if (!PassState.Alive(quadMat)) throw new InvalidOperationException("Nightfall-Fläche ohne Material");
            bool own = Native.Ptr(quadMat.GetTexture(MainTexId)) == picture.Pointer;
            LastWay = own ? "normales Bild" : "zweites Bild";
            if (!own) PassState.Texture(quadMat, MainTexId, picture);
            return;
        }

        if (!resolved)
        {
            resolved = true;
            savedMask = AccessTools.Field(ModTypes.Find("Nightfall.NightfallView"), "savedCullingMask");
            MaskLog.Info(savedMask != null ? "Nightfall ohne öffentliches Bild: der Stream zeigt bei 3D-Sicht die Sicht von oben."
                : "Nightfall ohne öffentliches Bild: der Stream zeigt bei 3D-Sicht das Standbild.");
        }
        if (savedMask?.GetValue(null) is not int mask || mask == int.MinValue) throw new InvalidOperationException("Nightfall ohne öffentliches Bild");
        Trees.Hide(quad);
        WorldMask = mask;
        LastWay = "Sicht von oben";
    }
}
