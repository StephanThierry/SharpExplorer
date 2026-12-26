using System.Text.Json;
using SharpExplorer.Core.Navigation;
using SharpExplorer.Core.Settings;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class SpringLoadControllerTests
{
    [Fact]
    public void CanSpringOpen_BlocksSelfAndDescendantsButAllowsSiblingsAndParent()
    {
        string[] sources = [@"D:\Work\FolderA"];

        Assert.False(SpringLoadController.CanSpringOpen(sources, @"D:\Work\FolderA"));
        Assert.False(SpringLoadController.CanSpringOpen(sources, @"D:\Work\FolderA\"));
        Assert.False(SpringLoadController.CanSpringOpen(sources, @"D:\Work\FolderA\Sub\Deep"));
        Assert.False(SpringLoadController.CanSpringOpen(sources, "d:/work/foldera/sub"));

        Assert.True(SpringLoadController.CanSpringOpen(sources, @"D:\Work\FolderB"));
        Assert.True(SpringLoadController.CanSpringOpen(sources, @"D:\Work\FolderAB"));
        Assert.True(SpringLoadController.CanSpringOpen(sources, @"D:\Work"));
        Assert.True(SpringLoadController.CanSpringOpen([], @"D:\Work\FolderA"));
    }

    [Fact]
    public void DwellLifecycle_RespectsCueDelayProgressAndFiresOnce()
    {
        var ctrl = new SpringLoadController(dwellMs: 700, slopPx: 6.0);
        string[] sources = [@"D:\Docs\report.pdf"];

        // Initial hover arms with 0 progress
        var t0 = ctrl.UpdateHover(2, @"D:\Docs\Archive", 100, 100, nowMs: 1000, sources, enabled: true);
        Assert.True(t0.IsArmed);
        Assert.False(t0.ShouldOpenNow);
        Assert.Equal(0.0, t0.Progress);

        // Within 50 ms cue delay -> still 0 progress
        var tCue = ctrl.Poll(1040);
        Assert.True(tCue.IsArmed);
        Assert.Equal(0.0, tCue.Progress);

        // Mid-dwell -> positive progress
        var tMid = ctrl.Poll(1375);
        Assert.True(tMid.IsArmed);
        Assert.False(tMid.ShouldOpenNow);
        Assert.InRange(tMid.Progress, 0.45, 0.55);

        // At 700 ms -> fires once
        var tFire = ctrl.Poll(1700);
        Assert.False(tFire.IsArmed);
        Assert.True(tFire.ShouldOpenNow);
        Assert.Equal(2, tFire.TargetIndex);
        Assert.Equal(@"D:\Docs\Archive", tFire.TargetPath);
        Assert.Equal(1.0, tFire.Progress);

        // Subsequent poll/hover does not fire again
        var tAgain = ctrl.Poll(1900);
        Assert.False(tAgain.ShouldOpenNow);
        Assert.False(tAgain.IsArmed);
    }

    [Fact]
    public void SlopMovementTargetChangeAndDisabledFlag_ResetCorrectly()
    {
        var ctrl = new SpringLoadController(dwellMs: 700, slopPx: 6.0);
        string[] sources = [@"D:\Docs\report.pdf"];

        ctrl.UpdateHover(1, @"D:\Docs\A", 50, 50, 1000, sources, enabled: true);

        // Small jitter (<= 6 px) preserves dwell progress
        var jitter = ctrl.UpdateHover(1, @"D:\Docs\A", 53, 54, 1400, sources, enabled: true);
        Assert.True(jitter.Progress > 0.4);

        // Large movement (> 6 px) resets dwell timer
        var reset = ctrl.UpdateHover(1, @"D:\Docs\A", 65, 50, 1450, sources, enabled: true);
        Assert.True(reset.IsArmed);
        Assert.Equal(0.0, reset.Progress);

        // Changing target resets dwell timer
        var newTarget = ctrl.UpdateHover(3, @"D:\Docs\B", 65, 50, 1900, sources, enabled: true);
        Assert.True(newTarget.IsArmed);
        Assert.Equal(3, newTarget.TargetIndex);
        Assert.Equal(0.0, newTarget.Progress);

        // Disabling cancels arming
        var disabled = ctrl.UpdateHover(3, @"D:\Docs\B", 65, 50, 2600, sources, enabled: false);
        Assert.False(disabled.IsArmed);
        Assert.False(disabled.ShouldOpenNow);
    }

    [Fact]
    public void AppSettings_SpringLoadedAndNavAnim_RoundTripAndClone()
    {
        var settings = new AppSettings
        {
            SpringLoadedFolders = false,
            NavAnimation = NavAnimMode.SubtleSlide,
        };

        var clone = settings.Clone();
        Assert.False(clone.SpringLoadedFolders);
        Assert.Equal(NavAnimMode.SubtleSlide, clone.NavAnimation);

        string json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        var loaded = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(loaded);
        Assert.False(loaded!.SpringLoadedFolders);
        Assert.Equal(NavAnimMode.SubtleSlide, loaded.NavAnimation);
    }
}
