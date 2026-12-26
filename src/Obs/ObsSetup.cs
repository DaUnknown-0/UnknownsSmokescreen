// Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
// "Add to OBS": legt das Stream-Fenster als Quelle in der aktuellen OBS-Szene an. Läuft nur auf einen Klick und
// in einem eigenen Hintergrund-Task, der Hauptthread liest nur Report und Busy.
//
// Ablauf:
//   1. Auf OBS warten (läuft nicht, oder WebSocket-Server aus: Hinweis zeigen, alle 1,5 s neu versuchen).
//   2. Quelle anlegen oder eine vorhandene richtigstellen. Fensterzuordnung immer "Titel muss übereinstimmen":
//      Spiel und Stream-Fenster gehören zum selben Programm, bei "gleiches Programm" nähme OBS das echte Spiel auf,
//      sobald das Stream-Fenster zu ist.
//   3. Zeigt die Szene schon das echte Spiel, übernimmt die Quelle dessen Platz, Größe und Ebene, und die alte
//      Quelle wird ausgeblendet (nicht gelöscht). Sonst: ganze Leinwand.
//   4. Melden, was geändert wurde und wo das echte Spiel sonst noch zu sehen ist.
// Füllt die Quelle die Szene nicht, bietet das Menü einen zweiten Knopf an (Start mit fill). Von selbst ändert die Mod
// die Größe einer vorhandenen Quelle nicht, sie kann Absicht sein.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace UnknownsSmokescreen.Obs;

internal enum ObsState { Waiting, Done, Failed }

/// <summary>What the menu shows. Immutable, replaced as a whole.</summary>
internal sealed class ObsReport
{
    internal readonly ObsState State;
    internal readonly string Head;
    internal readonly string[] Lines;
    /// <summary>The source is there but smaller than the scene.</summary>
    internal bool CanFill { get; init; }
    internal ObsReport(ObsState state, string head, params string[] lines) { State = state; Head = head; Lines = lines; }
}

/// <summary>The window to add and the game it stands for.</summary>
internal sealed class ObsTarget
{
    internal string Title, Class, Exe;
    internal int GameWidth, GameHeight, ScreenWidth, ScreenHeight;
    internal Func<bool> WindowOpen;

    // Schreibweise von OBS: Titel:Klasse:Programm, darin # als #22 und : als #3A
    internal string Window => $"{Encode(Title)}:{Encode(Class)}:{Encode(Exe)}";
    private static string Encode(string s) => s.Replace("#", "#22").Replace(":", "#3A");
}

internal static class ObsSetup
{
    private const string Name = "Smokescreen Stream";
    private const int WaitMs = 180_000, RetryMs = 1500, MatchTitle = 1;

    private static volatile ObsReport report;
    private static volatile CancellationTokenSource running;

    // Der Logger von BepInEx gehört dem Hauptthread, der holt die Zeilen dort ab
    private static readonly ConcurrentQueue<string> log = new();
    internal static bool TryDequeueLog(out string line) => log.TryDequeue(out line);

    internal static ObsReport Report => report;
    internal static bool Busy => running != null;

    internal static void Cancel()
    {
        var r = running;
        if (r == null) return;
        report = null;
        r.Cancel();
    }

    internal static void Start(ObsTarget target, bool fill = false)
    {
        if (Busy) return;
        var cancel = new CancellationTokenSource();
        running = cancel;
        Show(new ObsReport(ObsState.Waiting, "Looking for OBS ..."));
        Task.Run(async () =>
        {
            try { await Run(target, fill, cancel.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception e)
            {
                Show(new ObsReport(ObsState.Failed, "OBS did not accept the change.", e.Message, "You can still add the window by hand, see below."));
            }
            finally { running = null; }
        });
    }

    private static void Show(ObsReport r)
    {
        var old = report;
        report = r;
        if (old?.Head != r.Head) log.Enqueue("OBS: " + r.Head + (r.State == ObsState.Waiting ? "" : " " + string.Join(" ", r.Lines)));
    }

    // ---- Verbinden ----------------------------------------------------------------------------------------------

    private static async Task Run(ObsTarget target, bool fill, CancellationToken cancel)
    {
        long until = Environment.TickCount64 + WaitMs;
        while (Environment.TickCount64 < until)
        {
            cancel.ThrowIfCancellationRequested();
            var programs = ObsConnections.Running();
            if (programs.Count == 0)
                Show(new ObsReport(ObsState.Waiting, "Please start OBS.", "The source is added as soon as OBS is open."));
            else
            {
                foreach (var c in ObsConnections.Read(programs))
                {
                    if (!c.Enabled) continue;
                    ObsClient obs;
                    try { obs = await ObsClient.Connect(c.Port, c.Password, cancel).ConfigureAwait(false); }
                    catch (ObsAuthException)
                    {
                        Show(new ObsReport(ObsState.Failed, "OBS did not accept its own password.",
                            "In OBS: Tools > WebSocket Server Settings, press OK once, then try again."));
                        return;
                    }
                    catch (Exception) when (!cancel.IsCancellationRequested) { continue; } // Server startet noch
                    // Ab hier nicht mehr abbrechbar: eine halb umgebaute Szene wäre schlimmer als fünf Sekunden warten
                    using (obs) { await Add(obs, target, fill, CancellationToken.None).ConfigureAwait(false); }
                    return;
                }
                Show(new ObsReport(ObsState.Waiting, "One step in OBS, only needed once:",
                    "1. In OBS open Tools > WebSocket Server Settings.",
                    "2. Tick \"Enable WebSocket server\" and press OK.",
                    "The rest happens by itself. You can switch to OBS now."));
            }
            await Task.Delay(RetryMs, cancel).ConfigureAwait(false);
        }
        Show(new ObsReport(ObsState.Failed, "OBS was not reachable for 3 minutes.", "Click the button to try again, or add the window by hand, see below."));
    }

    // ---- Quelle anlegen -----------------------------------------------------------------------------------------

    private sealed class Item
    {
        internal string Scene, Source, Kind;
        internal int Id, Index;
        internal bool Enabled;
        internal JsonObject Transform;
    }

    private static async Task Add(ObsClient obs, ObsTarget target, bool fill, CancellationToken cancel)
    {
        Task<JsonObject> Ask(string type, JsonObject data = null) => obs.Request(type, data, cancel);

        var kinds = (await Ask("GetInputKindList", new JsonObject { ["unversioned"] = true }))["inputKinds"].AsArray();
        if (!kinds.Any(k => (string)k == "window_capture"))
        {
            Show(new ObsReport(ObsState.Failed, "This OBS has no window capture for Windows programs.", "Please add the window by hand, see below."));
            return;
        }
        string scene = (string)(await Ask("GetCurrentProgramScene"))["currentProgramSceneName"];

        // Alle Quellen einordnen: die eigene, das echte Spiel, ganze Bildschirme
        var own = new List<string>();
        var names = new HashSet<string>();
        var game = new HashSet<string>();
        var screens = new HashSet<string>();
        bool gameAudio = false;
        var audio = new Dictionary<string, bool>();
        foreach (var input in (await Ask("GetInputList"))["inputs"].AsArray())
        {
            string name = (string)input["inputName"], kind = (string)input["unversionedInputKind"];
            names.Add(name);
            if (kind == "monitor_capture") { screens.Add(name); continue; }
            if (kind != "window_capture" && kind != "game_capture") continue;
            var s = (await Ask("GetInputSettings", new JsonObject { ["inputName"] = name }))["inputSettings"];
            var window = ((string)s["window"] ?? "").Split(':');
            bool isOwn = window.Length == 3 && window[1] == target.Class;
            if (isOwn && kind == "window_capture") { own.Add(name); continue; }
            // Spielaufnahme ohne festes Fenster (Vollbild oder Taste) nimmt auch dieses Spiel
            bool any = kind == "game_capture" && (string)s["capture_mode"] != "window";
            if (any || window.Length == 3 && string.Equals(window[2], target.Exe, StringComparison.OrdinalIgnoreCase))
            {
                game.Add(name);
                audio[name] = (bool?)s["capture_audio"] ?? false;
            }
        }

        var here = await Items(obs, scene, cancel);
        var real = here.Where(i => game.Contains(i.Source)).ToList();
        // Platz der sichtbaren Spielquelle, sonst der ausgeblendeten; nur direkt in der Szene, nicht in Gruppen
        var model = real.Where(i => i.Scene == scene).OrderByDescending(i => i.Enabled).ThenByDescending(i => i.Index).FirstOrDefault();
        foreach (var i in real) if (i.Enabled && audio[i.Source]) gameAudio = true;

        // Settings: ein JsonObject darf nur einmal verwendet werden, deshalb je Anfrage ein neues
        JsonObject Settings()
        {
            var s = new JsonObject { ["window"] = target.Window, ["priority"] = MatchTitle };
            if (gameAudio) s["capture_audio"] = true; // der Spielton hing an der Quelle, die gleich ausgeblendet wird
            return s;
        }
        foreach (var name in own)
            await Ask("SetInputSettings", new JsonObject { ["inputName"] = name, ["inputSettings"] = Settings(), ["overlay"] = true });
        var video = await Ask("GetVideoSettings");
        double canvasW = (double)video["baseWidth"], canvasH = (double)video["baseHeight"];
        var mine = here.FirstOrDefault(i => own.Contains(i.Source));
        if (mine == null)
        {
            mine = new Item { Scene = scene };
            foreach (var name in own)
            {
                try
                {
                    mine.Id = (int)(await Ask("CreateSceneItem", new JsonObject { ["sceneName"] = scene, ["sourceName"] = name, ["sceneItemEnabled"] = true }))["sceneItemId"];
                    mine.Source = name;
                    break;
                }
                catch (ObsRequestException) { } // gelöschte Quelle, die OBS noch festhält: nicht mehr verwendbar
            }
            if (mine.Source == null)
            {
                mine.Source = Name;
                for (int n = 2; names.Contains(mine.Source); n++) mine.Source = $"{Name} {n}";
                var s = Settings();
                s["method"] = 0;          // automatisch
                s["client_area"] = true;  // ohne Fensterrahmen
                // OBS setzt den Zeiger nach der Lage des Stream-Fensters, im Vollbild wäre er versetzt
                s["cursor"] = false;
                mine.Id = (int)(await Ask("CreateInput", new JsonObject
                {
                    ["sceneName"] = scene, ["inputName"] = mine.Source, ["inputKind"] = "window_capture", ["inputSettings"] = s, ["sceneItemEnabled"] = true,
                }))["sceneItemId"];
            }
            mine.Transform = Place(fill ? null : model?.Transform, target, canvasW, canvasH);
            await Ask("SetSceneItemTransform", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = mine.Id, ["sceneItemTransform"] = mine.Transform });
            int index = model != null ? model.Index + 1 : AboveBackground(here.Where(i => i.Scene == scene), canvasW, canvasH);
            await Ask("SetSceneItemIndex", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = mine.Id, ["sceneItemIndex"] = index });
        }
        else
        {
            if (!mine.Enabled) await Enable(obs, mine, true, cancel);
            if (fill && mine.Scene == scene)
            {
                mine.Transform = Place(null, target, canvasW, canvasH);
                await Ask("SetSceneItemTransform", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = mine.Id, ["sceneItemTransform"] = mine.Transform });
            }
        }

        // Erst jetzt, wenn die neue Quelle steht, die echte ausblenden
        var hidden = new List<string>();
        foreach (var i in real)
            if (i.Enabled) { await Enable(obs, i, false, cancel); hidden.Add(i.Source); }

        // Andere Szenen, in denen das echte Spiel sichtbar ist
        var elsewhere = new List<string>();
        foreach (var s in (await Ask("GetSceneList"))["scenes"].AsArray())
        {
            string other = (string)s["sceneName"];
            if (other != scene && (await Items(obs, other, cancel)).Any(i => i.Enabled && game.Contains(i.Source))) elsewhere.Add(other);
        }

        var lines = new List<string>();
        bool small = mine.Scene == scene && !Fills(mine.Transform, canvasW, canvasH); // in einer Gruppe zählt deren Größe, nicht die Leinwand
        if (small) lines.Add("It does not fill the scene. The button below changes that.");
        if (hidden.Count > 0) lines.Add($"Hidden there, because it shows the real game: {Quote(hidden)}.");
        var screen = here.Where(i => i.Enabled && screens.Contains(i.Source)).Select(i => i.Source).ToList();
        if (screen.Count > 0) lines.Add($"CAREFUL: {Quote(screen)} shows your whole screen. Hide it while you play.");
        if (elsewhere.Count > 0) lines.Add($"CAREFUL: other scenes still show the real game: {Quote(elsewhere)}. Open each one in OBS and click here again.");
        if (!target.WindowOpen()) lines.Add("The picture appears once the stream window is on (Activation below).");
        else if (!await HasPicture(obs, mine, cancel)) lines.Add("OBS shows no picture yet. Check the source in OBS.");
        else lines.Add("Outside of rounds the stream stays grey until you close this menu.");
        Show(new ObsReport(ObsState.Done, $"Done: \"{mine.Source}\" is in the OBS scene \"{scene}\".", lines.ToArray()) { CanFill = small });
    }

    private static string Quote(IEnumerable<string> names) => string.Join(", ", names.Distinct().Select(n => $"\"{n}\""));

    /// <summary>Items of a scene, including those inside its groups.</summary>
    private static async Task<List<Item>> Items(ObsClient obs, string scene, CancellationToken cancel)
    {
        var list = new List<Item>();
        async Task Read(string type, string container)
        {
            var groups = new List<string>();
            foreach (var i in (await obs.Request(type, new JsonObject { ["sceneName"] = container }, cancel))["sceneItems"].AsArray())
            {
                var item = new Item
                {
                    Scene = container, Source = (string)i["sourceName"], Kind = (string)i["inputKind"], Id = (int)i["sceneItemId"], Index = (int)i["sceneItemIndex"],
                    Enabled = (bool)i["sceneItemEnabled"], Transform = i["sceneItemTransform"] as JsonObject,
                };
                list.Add(item);
                if ((bool?)i["isGroup"] == true && item.Enabled) groups.Add(item.Source);
            }
            foreach (var g in groups) await Read("GetGroupSceneItemList", g);
        }
        await Read("GetSceneItemList", scene);
        return list;
    }

    private static Task Enable(ObsClient obs, Item i, bool on, CancellationToken cancel) =>
        obs.Request("SetSceneItemEnabled", new JsonObject { ["sceneName"] = i.Scene, ["sceneItemId"] = i.Id, ["sceneItemEnabled"] = on }, cancel);

    private static async Task<bool> HasPicture(ObsClient obs, Item i, CancellationToken cancel)
    {
        for (int n = 0; n < 10; n++)
        {
            var t = (await obs.Request("GetSceneItemTransform", new JsonObject { ["sceneName"] = i.Scene, ["sceneItemId"] = i.Id }, cancel))["sceneItemTransform"];
            if ((double)t["sourceWidth"] > 0) return true;
            await Task.Delay(500, cancel).ConfigureAwait(false);
        }
        return false;
    }

    /// <summary>Transform for the new item: the place of the item that showed the real game, otherwise the whole canvas.
    /// Always with a bounding box, so the picture keeps its size in the scene when the game resolution changes.</summary>
    private static JsonObject Place(JsonObject old, ObsTarget target, double canvasW, double canvasH)
    {
        const int leftTop = 5, center = 0;
        var t = new JsonObject
        {
            ["positionX"] = 0, ["positionY"] = 0, ["alignment"] = leftTop, ["rotation"] = 0, ["scaleX"] = 1, ["scaleY"] = 1,
            ["cropLeft"] = 0, ["cropRight"] = 0, ["cropTop"] = 0, ["cropBottom"] = 0,
            ["boundsType"] = "OBS_BOUNDS_SCALE_INNER", ["boundsAlignment"] = center, ["boundsWidth"] = canvasW, ["boundsHeight"] = canvasH,
        };
        if (old == null) return t;
        double Get(string key) => (double?)old[key] ?? 0;
        double w = 0, h = 0;
        string bounds = (string)old["boundsType"];
        if (bounds != "OBS_BOUNDS_NONE") { w = Get("boundsWidth"); h = Get("boundsHeight"); }
        else
        {
            // Ohne laufende Aufnahme kennt OBS die Größe der alten Quelle nicht (0). Liegt sie in der Ecke, wo OBS neue
            // Quellen ablegt, gilt die ganze Leinwand.
            double sourceW = Get("sourceWidth"), sourceH = Get("sourceHeight");
            if ((sourceW < 1 || sourceH < 1) && Get("positionX") == 0 && Get("positionY") == 0) return t;
            // OBS meldet nur die Größe von eben. Among Us startet in einem kleinen Fenster (800x450) und wechselt erst
            // danach auf seine Auflösung, wer in dieser Zeit klickt, bekäme eine viel zu kleine Quelle. Deshalb gewinnt die
            // Größe, bei der die alte Quelle die Leinwand füllt: die von eben, die des Spiels oder die des Bildschirms.
            // Füllt keine, war der Platz kleiner gedacht, dann zählt die größere von Quelle und Spiel.
            (double W, double H) Size(double pw, double ph) => pw < 1 || ph < 1 ? (0, 0)
                : ((pw - Get("cropLeft") - Get("cropRight")) * Math.Abs(Get("scaleX")), (ph - Get("cropTop") - Get("cropBottom")) * Math.Abs(Get("scaleY")));
            var seen = Size(sourceW, sourceH);
            var game = Size(target.GameWidth, target.GameHeight);
            var full = new[] { seen, game, Size(target.ScreenWidth, target.ScreenHeight) }.FirstOrDefault(r =>
                r.W <= canvasW * 1.01 && r.H <= canvasH * 1.01 && (r.W >= canvasW * 0.99 || r.H >= canvasH * 0.99));
            (w, h) = full.W > 0 ? full : seen.W * seen.H >= game.W * game.H ? seen : game;
        }
        if (w < 16 || h < 16) return t;
        foreach (var key in new[] { "positionX", "positionY", "rotation" }) t[key] = Get(key);
        foreach (var key in new[] { "alignment", "cropLeft", "cropRight", "cropTop", "cropBottom" }) t[key] = (int)Get(key);
        if (bounds != "OBS_BOUNDS_NONE") { t["boundsType"] = bounds; t["boundsAlignment"] = (int)Get("boundsAlignment"); }
        t["boundsWidth"] = w;
        t["boundsHeight"] = h;
        return t;
    }

    /// <summary>Whether the item covers the whole canvas (a pixel of rounding is allowed).</summary>
    private static bool Fills(JsonObject t, double canvasW, double canvasH)
    {
        if (t == null) return true;
        bool box = (string)t["boundsType"] != "OBS_BOUNDS_NONE";
        double w = (double?)t[box ? "boundsWidth" : "width"] ?? 0, h = (double?)t[box ? "boundsHeight" : "height"] ?? 0;
        return w < 1 || h < 1 || w >= canvasW * 0.99 && h >= canvasH * 0.99;
    }

    /// <summary>Without a game source in the scene: directly above the topmost visible picture that fills the canvas
    /// (background), below webcam, chat and alerts. Browser sources are alerts and overlays, never background.</summary>
    private static int AboveBackground(IEnumerable<Item> items, double canvasW, double canvasH)
    {
        int index = 0;
        foreach (var i in items)
            if (i.Enabled && i.Kind != "browser_source" && i.Transform != null && (double?)i.Transform["width"] >= canvasW * 0.95 && (double?)i.Transform["height"] >= canvasH * 0.95)
                index = Math.Max(index, i.Index + 1);
        return index;
    }
}
