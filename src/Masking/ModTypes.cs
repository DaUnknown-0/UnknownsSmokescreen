// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
using System;

namespace UnknownsSmokescreen.Masking;

/// <summary>Typen anderer Mods über ihren vollen Namen. AccessTools.TypeByName liest dafür die Typlisten aller Assemblies,
/// samt der erzeugten Il2Cpp-Bibliotheken: das dauert je Aufruf so lange, dass es in einer Runde ruckelt.</summary>
internal static class ModTypes
{
    internal static Type Find(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) continue;
            try { if (assembly.GetType(fullName, false) is Type t) return t; } catch { }
        }
        return null;
    }
}
