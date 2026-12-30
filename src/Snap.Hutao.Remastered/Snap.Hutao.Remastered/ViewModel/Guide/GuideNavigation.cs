// Copyright (c) Snap Hutao RP. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.ViewModel.Guide;

public static class GuideNavigation
{
    public static uint Normalize(uint state) => Math.Min(state, (uint)GuideState.Completed);

    /// <summary>
    /// The mini toolbox has no static resource preload or material gallery steps.
    /// Older builds persisted those steps at numeric values 5, 6, or 7; resume those
    /// profiles at Completed so the next launch opens the main window directly.
    /// </summary>
    public static uint NormalizePersistedState(uint state)
    {
        uint normalized = Normalize(state);
        return normalized is (uint)GuideState.StaticResourceSetting
            or (uint)GuideState.StaticResourceBegin
            or (uint)GuideState.Completion
            ? (uint)GuideState.Completed
            : normalized;
    }

    public static uint NormalizeResourceStep(uint state, bool preloadResources)
    {
        uint normalized = Normalize(state);
        return normalized is (uint)GuideState.StaticResourceSetting or (uint)GuideState.StaticResourceBegin
            ? (uint)GuideState.Completion
            : normalized;
    }

    public static bool ShouldPreloadResources(bool hasBundledImages) => false;

    public static uint VisibleState(uint state)
    {
        uint normalized = NormalizeResourceStep(state, false);
        return Math.Min(normalized, (uint)GuideState.Completion);
    }

    public static int StepIndex(uint state)
    {
        uint visible = VisibleState(state);
        return visible >= (uint)GuideState.Completion ? 5 : (int)visible;
    }

    public static bool IsFinalStep(uint state) => VisibleState(state) >= (uint)GuideState.Completion;

    public static GuideState StateAfterDownload(bool skipRequested, int remaining) => GuideState.Completion;
}
