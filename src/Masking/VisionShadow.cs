// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Öffentlicher Sichtradius. Aufbau im Spiel (erkundet, dump_morphling.txt):
//   LightSource.lightChild (MeshRenderer, Layer Shadow) trägt das Material "LightCutaway" mit _LightRadius.
//   Die ShadowCamera (eigene Kamera, Ersatz-Shader, Ziel "ShadowTexture" 512x512) zeichnet Licht und Wände
//   in diese Textur. Das ShadowQuad vor der Hauptkamera legt sie als Dunkel über die Welt und verdeckt per
//   Stencil auch Spieler im Dunkel.
// Öffentlich: _LightRadius auf den Crew-Radius setzen, die ShadowCamera ein zweites Mal in eine eigene Textur
// zeichnen lassen und dem ShadowQuad für den Durchgang diese Textur geben. Die echte ShadowTexture wird nie
// beschrieben; Radius und Quad-Textur stellt PassState.Restore() im selben Bildende zurück.
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class VisionShadow
{
    private static readonly int LightRadiusId = Shader.PropertyToID("_LightRadius");
    private static readonly int ConeSizeId = Shader.PropertyToID("_FlashlightSize");
    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");

    private static ShadowCollab collab;
    private static Material cutaway;
    private static float radius, coneSize;
    private static bool cone;
    private static bool pending;
    private static RenderTexture own;
    private static long nextLookup;

    internal static void Reset()
    {
        collab = null;
        cutaway = null;
        pending = false;
    }

    internal static void Prepare(LightSource light, float crewRadius, bool withCone, float coneWidth)
    {
        pending = false;
        cutaway = null;
        if (PassState.Alive(light.lightChild))
        {
            var r = light.lightChild.GetComponent<Renderer>();
            if (PassState.Alive(r)) cutaway = r.sharedMaterial;
        }
        if (!PassState.Alive(cutaway)) cutaway = light.lightCutawayMaterial;
        if (!PassState.Alive(cutaway) || !cutaway.Has(LightRadiusId))
            throw new System.InvalidOperationException("Lichtmaterial ohne _LightRadius");
        if (!PassState.Alive(collab))
        {
            // Suche höchstens einmal je Sekunde; ohne Schattenaufbau ist das Bild ungültig (Im Zweifel dicht).
            if (System.Environment.TickCount64 < nextLookup) throw new System.InvalidOperationException("kein Schattenaufbau");
            nextLookup = System.Environment.TickCount64 + 1000;
            collab = Object.FindObjectOfType<ShadowCollab>();
            if (!PassState.Alive(collab)) throw new System.InvalidOperationException("kein Schattenaufbau");
        }
        radius = crewRadius;
        cone = withCone;
        // so rechnet das Spiel die Breite in LightSource.Update um; die Richtung (_FlashlightAngle) schreibt es immer
        coneSize = Mathf.Clamp(coneWidth * 2f * (crewRadius + 0.249f), 0f, crewRadius + 0.249f);
        pending = true;
    }

    internal static void Render()
    {
        if (!pending) return;
        pending = false;
        var cam = collab.ShadowCamera;
        var quad = collab.ShadowQuad;
        if (!PassState.Alive(cam) || !PassState.Alive(quad)) throw new System.InvalidOperationException("Schattenkamera fehlt");
        var real = cam.targetTexture;
        if (!PassState.Alive(real)) throw new System.InvalidOperationException("ShadowTexture fehlt");
        if (!PassState.Alive(own) || own.width != real.width || own.height != real.height || own.format != real.format)
        {
            if (PassState.Alive(own)) { own.Release(); Object.Destroy(own); }
            own = new RenderTexture(real.width, real.height, real.depth, real.format)
            {
                name = "SmokescreenPublicShadow",
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = real.filterMode,
                wrapMode = real.wrapMode,
            };
            own.Create();
        }
        PassState.Float(cutaway, LightRadiusId, radius);
        PassState.Keyword(cutaway, LightSource.FLASHLIGHT_KEYWORD, cone);
        if (cone) PassState.Float(cutaway, ConeSizeId, coneSize);
        cam.targetTexture = own;
        try { cam.Render(); }
        finally { cam.targetTexture = real; }
        var mat = quad.sharedMaterial;
        if (!PassState.Alive(mat)) throw new System.InvalidOperationException("ShadowQuad ohne Material");
        PassState.Texture(mat, MainTexId, own);
    }
}
