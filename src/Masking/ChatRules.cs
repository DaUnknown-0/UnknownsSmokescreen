// Unknown's Smokescreen, Baustein "Maske". Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
//
// Chat in der öffentlichen Fassung.
//   Spielphase (kein Meeting): der ganze Chat fehlt öffentlich (Knopf, Hinweispunkt, Fenster, Blasen). So sieht es
//     bei einem lebenden Crewmate aus; Lovers-Chat und Geisterchat sind damit abgedeckt.
//   Meeting (samt Ergebnis): der Chat ist öffentlich sichtbar, aber nur mit Blasen, die ein gewöhnlicher Crewmate im
//     selben Zustand (lebend oder tot) ebenfalls hätte. Die Regel schließt standardmäßig: öffentlich ist eine Blase
//     nur, wenn sie
//       - als gewöhnliche Chatnachricht eines Spielers für alle ankam (RPC SendChat / SendQuickChat, oder die
//         eigene Nachricht über RpcSendChat), oder eine Notiz des Grundspiels ist (AddChatNote, z. B. "hat
//         abgestimmt"), und
//       - bei der Ankunft Meeting, Lobby oder der lokale Spieler tot war (sonst sieht nur ein Lover sie), und
//       - ihr Text seit der Einordnung unverändert ist (Blasen kommen aus einem Pool und werden wiederverwendet).
//     Alles andere (lokal eingefügte Rollen- und Systemmeldungen von TOR oder anderen Mods, Lovers-Nachrichten aus
//     der Spielphase, Warnungen) fehlt öffentlich, auch später im Verlauf.
//   Lücken: öffentliche Blasen rücken im Durchgang über die fehlenden privaten nach (Lage nur im Durchgang, im
//     selben Bildende zurückgestellt). Der Hinweispunkt leuchtet öffentlich nur nach einer öffentlichen Blase.
//   Namensfarbe in Blasen (Impostor sehen Teamkollegen und Spy rot): öffentlich weiß.
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace UnknownsSmokescreen.Masking;

internal static class ChatRules
{
    private sealed class Mark { public string Text; public bool Public; }
    private static readonly Dictionary<IntPtr, Mark> marks = new();

    /// <summary>Tiefe der laufenden gewöhnlichen Chat-Zustellung (RPC oder eigene Nachricht).</summary>
    internal static int Delivering;
    private static bool publicUnread;
    internal static int LastPrivate, LastPublic;

    internal static void SceneChanged()
    {
        marks.Clear();
        publicUnread = false;
    }

    private static PoolableBehavior Newest(ChatController chat)
    {
        try
        {
            var list = chat.chatBubblePool.activeChildren;
            return list != null && list.Count > 0 ? list[list.Count - 1] : null;
        }
        catch { return null; }
    }

    internal static IntPtr NewestPointer(ChatController chat)
    {
        var b = Newest(chat);
        return PassState.Alive(b) ? b.Pointer : IntPtr.Zero;
    }

    /// <summary>Nach ChatController.AddChat / AddChatNote: die neue Blase einordnen.</summary>
    internal static void Added(ChatController chat, IntPtr before, bool note)
    {
        var hud = HudManager._instance;
        if (!PassState.Alive(chat) || !PassState.Alive(hud) || !PassState.Alive(hud.Chat) || chat.Pointer != hud.Chat.Pointer) return;
        var pb = Newest(chat);
        if (!PassState.Alive(pb) || pb.Pointer == before) return;
        var bubble = pb.TryCast<ChatBubble>();
        if (bubble == null) return;
        var local = PlayerControl.LocalPlayer;
        bool dead = PassState.Alive(local) && local.Data != null && local.Data.IsDead;
        bool openPhase = PassState.Alive(MeetingHud.Instance) || PassState.Alive(LobbyBehaviour.Instance) || dead;
        bool isPublic = (note || Delivering > 0) && openPhase;
        marks[bubble.Pointer] = new Mark { Text = TextOf(bubble), Public = isPublic };
        if (isPublic && !chat.IsOpenOrOpening) publicUnread = true;
        if (marks.Count > 512) Prune(chat);
    }

    private static string TextOf(ChatBubble b) => PassState.Alive(b.TextArea) ? Texts.Of(b.TextArea) : "";

    private static readonly HashSet<IntPtr> live = new();
    private static readonly List<IntPtr> stale = new();

    private static void Prune(ChatController chat)
    {
        live.Clear();
        stale.Clear();
        var list = chat.chatBubblePool.activeChildren;
        for (int i = 0; i < list.Count; i++) if (PassState.Alive(list[i])) live.Add(list[i].Pointer);
        foreach (var k in marks.Keys) if (!live.Contains(k)) stale.Add(k);
        foreach (var k in stale) marks.Remove(k);
    }

    private static bool IsPublic(ChatBubble b) => marks.TryGetValue(b.Pointer, out var m) && m.Public && m.Text == TextOf(b);

    private sealed class Row { public ChatBubble Bubble; public float Y; public bool Public; }
    private static readonly List<Row> rows = new();
    private static readonly List<Row> rowPool = new();
    private static readonly Comparison<Row> byHeight = (a, c) => a.Y.CompareTo(c.Y);

    internal static void Apply(ChatController chat, bool localDead)
    {
        LastPrivate = LastPublic = 0;
        if (!PassState.Alive(chat)) return;
        // Außerhalb des Meetings hat ein lebender Crewmate keinen Chat (nur Lovers), ein Geist immer.
        if (!PassState.Alive(MeetingHud.Instance) && !localDead) { Trees.Hide(chat); return; }
        if (chat.IsOpenOrOpening) publicUnread = false;
        if (PassState.Alive(chat.chatNotifyDot) && !publicUnread) Trees.Hide(chat.chatNotifyDot);

        var list = chat.chatBubblePool.activeChildren;
        if (list == null) return;
        rows.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            var pb = list[i];
            if (!PassState.Alive(pb) || !pb.IsInScene()) continue;
            var b = pb.TryCast<ChatBubble>();
            if (b == null) continue;
            var row = rowPool.Count > rows.Count ? rowPool[rows.Count] : null;
            if (row == null) { row = new Row(); rowPool.Add(row); }
            row.Bubble = b;
            row.Y = b.LocalPos().y;
            row.Public = IsPublic(b);
            rows.Add(row);
        }
        if (rows.Count == 0) return;
        rows.Sort(byHeight);
        // Von unten nach oben: jede private Blase gibt ihren Platz (Abstand zur nächsten darüber) frei, alle
        // öffentlichen darüber rücken um diesen Platz nach unten.
        float shift = 0f;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (!r.Public)
            {
                Trees.Hide(r.Bubble);
                LastPrivate++;
                if (i + 1 < rows.Count) shift += rows[i + 1].Y - r.Y;
                continue;
            }
            LastPublic++;
            if (shift > 0.0001f)
            {
                var p = r.Bubble.LocalPos();
                PassState.LocalPosition(r.Bubble.transform, new Vector3(p.x, p.y - shift, p.z));
            }
            var name = r.Bubble.NameText;
            if (PassState.Alive(name))
            {
                var c = Texts.ColorOf(name);
                if (c.r < 0.99f || c.g < 0.99f || c.b < 0.99f) PassState.TextColor(name, new Color(1f, 1f, 1f, c.a));
            }
        }
        for (int i = 0; i < rows.Count; i++) rows[i].Bubble = null;
    }
}
