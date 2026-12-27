// Copyright (c) Snap Hutao RP. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.ViewModel.Guide;

public static class GuideNavigation
{
    public static uint Normalize(uint state) => Math.Min(state, (uint)GuideState.Completed);

    /// <summary>
    /// The mini toolbox has no material gallery. Older builds persisted the optional step
    /// at numeric value 7; resume those profiles at Completed so the next launch opens
    /// the main window directly.
    /// </summary>
    public static uint NormalizePersistedState(uint state)
    {
        uint normalized = Normalize(state);
        return normalized == (uint)GuideState.Completion ? (uint)GuideState.Completed : normalized;
    }

    public static uint NormalizeResourceStep(uint state, bool preloadResources)
    {
        uint normalized = Normalize(state);
        return !preloadResources && normalized is (uint)GuideState.StaticResourceSetting or (uint)GuideState.StaticResourceBegin
            ? (uint)GuideState.Completion
            : normalized;
    }

    public static bool ShouldPreloadResources(bool hasBundledImages) => !hasBundledImages;

    public static uint VisibleState(uint state) => Math.Min(state, (uint)GuideState.Completion);

    public static int StepIndex(uint state) => (int)VisibleState(state);

    public static bool IsFinalStep(uint state) => state >= (uint)GuideState.Completion;

    public static GuideState StateAfterDownload(bool skipRequested, int remaining) => skipRequested || remaining == 0 ? GuideState.Completion : GuideState.StaticResourceSetting;
}
