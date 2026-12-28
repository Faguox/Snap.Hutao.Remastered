using Snap.Hutao.Remastered.ViewModel.Guide;

namespace Snap.Hutao.Remastered.Test.RuntimeBehavior;

[TestClass]
public sealed class GuideNavigationTest
{
    [TestMethod]
    public void DownloadStateAlwaysContinuesToCompletion()
    {
        Assert.AreEqual(GuideState.Completion, GuideNavigation.StateAfterDownload(false, 1));
        Assert.AreEqual(GuideState.Completion, GuideNavigation.StateAfterDownload(false, 0));
        Assert.AreEqual(GuideState.Completion, GuideNavigation.StateAfterDownload(true, 20));
    }

    [TestMethod]
    public void LegacyResourceStepsMapToFinalStep()
    {
        Assert.IsTrue(GuideNavigation.IsFinalStep((uint)GuideState.StaticResourceSetting));
        Assert.IsTrue(GuideNavigation.IsFinalStep((uint)GuideState.StaticResourceBegin));
        Assert.IsTrue(GuideNavigation.IsFinalStep((uint)GuideState.Completion));
        Assert.IsFalse(GuideNavigation.IsFinalStep((uint)GuideState.Environment));
        Assert.AreEqual(5, GuideNavigation.StepIndex((uint)GuideState.Completion));
    }

    [TestMethod]
    public void LegacyResourceAndOptionalStepsCompleteForToolboxUsers()
    {
        Assert.AreEqual((uint)GuideState.Completed, GuideNavigation.NormalizePersistedState((uint)GuideState.StaticResourceSetting));
        Assert.AreEqual((uint)GuideState.Completed, GuideNavigation.NormalizePersistedState((uint)GuideState.StaticResourceBegin));
        Assert.AreEqual((uint)GuideState.Completed, GuideNavigation.NormalizePersistedState((uint)GuideState.Completion));
        Assert.AreEqual((uint)GuideState.Completed, GuideNavigation.NormalizePersistedState((uint)GuideState.Completed));
        Assert.AreEqual((uint)GuideState.Language, GuideNavigation.NormalizePersistedState((uint)GuideState.Language));
    }
}
