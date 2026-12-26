// Unknown's Smokescreen. Copyright (C) 2026 DaUnknown-0. GPL-3.0-or-later.
using System;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace UnknownsSmokescreen;

/// <summary>The updater of this mod; the work is done in src/ModUpdater.cs, the file all mods share. The Mod Manager finds
/// these names by reflection. Shows something only in the main menu, never in a lobby or a round.</summary>
public class SmokescreenUpdater : MonoBehaviour
{
    public static SmokescreenUpdater Instance { get; private set; }

    public SmokescreenUpdater(IntPtr ptr) : base(ptr) { }

    private UpdaterCore core;

    public void Awake()
    {
        if (Instance) Destroy(Instance);
        Instance = this;
        core = new UpdaterCore(this, new UpdaterSetup
        {
            Repo = "UnknownsSmokescreen", Dll = "UnknownsSmokescreen.dll", Name = SmokescreenPlugin.Name,
            Running = System.Version.Parse(SmokescreenPlugin.Version), Log = SmokescreenPlugin.Logger,
            Color = new Color(0.81f, 0.83f, 0.86f),   // lighter than in the Mod Manager, the grey was hard to read on the button
            ButtonX = 0.629f, ButtonHeight = 0.124f, AnnouncementNumber = 6978,
        });
    }

    public void Start() => core.Start();

    [HideFromIl2Cpp] public bool HasUpdate() => core.HasUpdate;
    [HideFromIl2Cpp] public void TriggerUpdateFromManager() => core.InstallUpdate();
    [HideFromIl2Cpp] public int GetUpdateState() => core.State;
    [HideFromIl2Cpp] public float GetUpdateProgress() => core.Progress;
    [HideFromIl2Cpp] public bool GetCheckCompleted() => core.CheckCompleted;
    [HideFromIl2Cpp] public void TriggerCheckFromManager() => core.Check();
    [HideFromIl2Cpp] public string GetReleaseNotes() => core.ReleaseNotes;
    [HideFromIl2Cpp] public bool HasChannelRelease(bool stable) => core.HasChannelRelease(stable);
    [HideFromIl2Cpp] public void TriggerChannelSwitch(bool stable) => core.InstallChannel(stable);
    [HideFromIl2Cpp] public bool ReleasesLoaded() => core.ReleasesLoaded;
}
