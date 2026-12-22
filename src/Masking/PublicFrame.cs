// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Schnittstelle zur Ausgabe (VORGABE.md, Abschnitt "Schnittstelle zwischen den beiden Teilen"):
// je angezeigtem Spielbild eine RenderTexture mit der öffentlichen Fassung, eine laufende Bildnummer und das
// Kennzeichen "gültig". Ohne gesetztes Kennzeichen darf die Ausgabe das Bild nicht zeigen.
using System;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

public static class PublicFrame
{
    /// <summary>Öffentliche Fassung des zuletzt angezeigten Spielbilds, Größe = Spielbild. Kann null sein.</summary>
    public static RenderTexture Texture { get; internal set; }

    /// <summary>Zählt jedes Spielbild, für das der Baustein gelaufen ist (gültig oder nicht).</summary>
    public static long Number { get; internal set; }

    /// <summary>Nur wenn true, enthält <see cref="Texture"/> die öffentliche Fassung des Bildes <see cref="Number"/>.</summary>
    public static bool Valid { get; internal set; }

    /// <summary>Kurzer Grund, warum das Bild gerade gültig oder ungültig ist (für Log und Zustandsanzeige).</summary>
    public static string State { get; internal set; } = "start";

    /// <summary>Wie das gültige Bild entstand: "mask" (Zusatzdurchgang mit Maske) oder "copy" (Spielbild außerhalb
    /// einer Runde, unverändert übernommen, z. B. Hauptmenü, Lobby, Endbildschirm).</summary>
    public static string Mode { get; internal set; } = "none";

    /// <summary>CPU-Zeit des Bausteins im letzten Bild (Millisekunden, ohne GPU-Zeit).</summary>
    public static double LastCpuMilliseconds { get; internal set; }

    /// <summary>Wird einmal je Bild am Bildende aufgerufen, nachdem <see cref="Texture"/> geschrieben (oder als
    /// ungültig markiert) wurde. Hier ruft die Ausgabe später Present(rt) auf. Ausnahmen der Empfänger werden
    /// abgefangen und machen nur den Empfänger, nicht die Maske ungültig.</summary>
    public static event Action<RenderTexture, bool> Produced;

    /// <summary>Schaltet den Baustein an oder aus (für Messungen und das Einstellungsmenü). Aus = kein Durchgang,
    /// Kennzeichen ungültig.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Anmeldestelle für andere Mods: <paramref name="renderer"/> zeigt etwas, das nur der lokale Spieler
    /// wegen seiner Rolle sieht, und fehlt deshalb in der öffentlichen Fassung. Solange ein gemeldeter Renderer
    /// sichtbar ist, wird auch außerhalb einer Runde nicht das fertige Spielbild übernommen. Zerstörte Renderer
    /// räumen sich selbst; doppeltes Melden schadet nicht. Nur auf dem Unity-Hauptthread aufrufen. Andere Mods
    /// erreichen das ohne festen Verweis per Reflection auf "UnknownsSmokescreen.Masking.PublicFrame".</summary>
    public static void RegisterPrivate(Renderer renderer) => PrivateRegistry.Add(renderer);

    /// <summary>Hebt <see cref="RegisterPrivate(Renderer)"/> auf.</summary>
    public static void UnregisterPrivate(Renderer renderer) => PrivateRegistry.Remove(renderer);

    /// <summary>Wie <see cref="RegisterPrivate(Renderer)"/>, aber für einen ganzen Teilbaum: jeder Renderer unter
    /// <paramref name="root"/>, auch später angelegte, fehlt öffentlich.</summary>
    public static void RegisterPrivateTree(GameObject root) => PrivateRegistry.Add(root);

    /// <summary>Hebt <see cref="RegisterPrivateTree(GameObject)"/> auf.</summary>
    public static void UnregisterPrivateTree(GameObject root) => PrivateRegistry.Remove(root);

    /// <summary>Anzahl der gemeldeten, noch nicht zerstörten Einträge (Stand des letzten Durchgangs).</summary>
    public static int PrivateCount => PrivateRegistry.Count;

    /// <summary>Reflection-Ziele aus The Other Roles oder Unknown's Collection, die beim Start fehlten. In Lagen, in
    /// denen eine solche Regel gebraucht würde, ist das Bild ungültig (State beginnt mit "lücke:").</summary>
    public static System.Collections.Generic.IReadOnlyList<string> MissingTargets => SelfCheck.Missing;

    private static Action<RenderTexture, bool> listOf;
    private static Delegate[] receivers;

    internal static void Raise()
    {
        var handler = Produced;
        if (handler == null) return;
        if (!ReferenceEquals(handler, listOf)) { listOf = handler; receivers = handler.GetInvocationList(); }
        foreach (Action<RenderTexture, bool> one in receivers)
        {
            try { one(Texture, Valid); }
            catch (Exception e) { MaskLog.Warn("Empfänger von PublicFrame.Produced warf: " + e.Message); }
        }
    }

    /// <summary>Startet den Baustein. Einmal aus Load() des Plugins aufrufen.</summary>
    public static void Install(BepInEx.Unity.IL2CPP.BasePlugin plugin)
    {
        MaskLog.Source = plugin.Log;
        MaskPatches.Apply();
        plugin.AddComponent<MaskRunner>();
        MaskLog.Info("Maske installiert.");
    }
}

internal static class MaskLog
{
    internal static BepInEx.Logging.ManualLogSource Source;
    private static string lastWarn;
    private static int repeat;
    internal static void Info(string s) => Source?.LogInfo("[Maske] " + s);
    internal static void Warn(string s)
    {
        // gleiche Warnung nicht in jedem Bild ins Log schreiben
        if (s == lastWarn) { if (++repeat % 600 != 0) return; s += $" (x{repeat})"; }
        else { lastWarn = s; repeat = 0; }
        Source?.LogWarning("[Maske] " + s);
    }
}
