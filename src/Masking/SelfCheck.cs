// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Selbstprüfung der Reflection-Ziele ("Im Zweifel dicht"). Einige Regeln brauchen nicht öffentliche Felder von
// The Other Roles oder Unknown's Collection. Fehlt ein Ziel (anderer Stand der Mod), entfällt die Regel nicht
// still: beim Start steht je fehlendem Ziel eine Logzeile, und in der Lage, in der die Regel gebraucht würde,
// wirft die Regel eine MaskGapException. MaskRunner meldet das Bild dann ungültig mit Grund ("lücke: ...").
using System;
using System.Collections.Generic;

namespace UnknownsSmokescreen.Masking;

/// <summary>Eine Regel kann in der aktuellen Lage nicht dicht arbeiten, weil ihr Reflection-Ziel fehlt.</summary>
internal sealed class MaskGapException : Exception
{
    internal MaskGapException(string why) : base(why) { }
}

internal static class SelfCheck
{
    internal static readonly List<string> Missing = new();
    internal static int Checked;
    private static bool ran;

    /// <summary>Zählt ein geprüftes Ziel; fehlt es, steht es einmal im Log und in <see cref="Missing"/>.</summary>
    internal static bool Note(string target, bool present)
    {
        Checked++;
        if (present) return true;
        if (!Missing.Contains(target))
        {
            Missing.Add(target);
            MaskLog.Warn("Selbstprüfung: Ziel fehlt: " + target + " (betroffene Lage wird ungültig gemeldet)");
        }
        return false;
    }

    /// <summary>Einmal beim ersten Bild, wenn alle Plugins geladen sind.</summary>
    internal static void Run()
    {
        if (ran) return;
        ran = true;
        try
        {
            TorAccess.Touch();
            CollectionRules.Resolve();
            MaskLog.Info($"Selbstprüfung: {Checked} Ziele geprüft, {Missing.Count} fehlen" +
                         (Missing.Count > 0 ? ": " + string.Join(", ", Missing) : "."));
        }
        catch (Exception e) { MaskLog.Warn("Selbstprüfung: " + e.Message); }
    }

    internal static void Gap(string why) => throw new MaskGapException(why);
}
