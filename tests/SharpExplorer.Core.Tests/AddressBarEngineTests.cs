using SharpExplorer.Core.Navigation;
using Xunit;

namespace SharpExplorer.Core.Tests;

public sealed class AddressBarEngineTests
{
    [Fact]
    public void IsCompletable_AcceptsUncDriveRootAndLeadingSlash()
    {
        Assert.True(AddressBarEngine.IsCompletable(@"\"));
        Assert.True(AddressBarEngine.IsCompletable(@"\\"));
        Assert.True(AddressBarEngine.IsCompletable(@"\\nas.protek.dk\"));
        Assert.True(AddressBarEngine.IsCompletable("C:"));
        Assert.True(AddressBarEngine.IsCompletable(@"C:\Users"));
        Assert.False(AddressBarEngine.IsCompletable("relative"));
    }

    [Fact]
    public void SuggestPrefixes_OffersUncServerNextSegmentAndFullPaths()
    {
        var visits = new[]
        {
            new FolderVisit(@"\\nas.protek.dk\software\Install", 20, 3),
            new FolderVisit(@"\\nas.protek.dk\software\Tools", 10, 1),
            new FolderVisit(@"C:\Users\me\Docs", 30, 5),
        };

        Assert.Equal(
            [
                @"\\nas.protek.dk",
                @"\\nas.protek.dk\software\Install",
                @"\\nas.protek.dk\software\Tools",
            ],
            AddressBarEngine.SuggestPrefixes(visits, @"\", 8));

        Assert.Equal(
            [
                @"\\nas.protek.dk",
                @"\\nas.protek.dk\software\Install",
                @"\\nas.protek.dk\software\Tools",
            ],
            AddressBarEngine.SuggestPrefixes(visits, @"\\nas", 8));

        Assert.Equal(
            [
                @"\\nas.protek.dk\software",
                @"\\nas.protek.dk\software\Install",
                @"\\nas.protek.dk\software\Tools",
            ],
            AddressBarEngine.SuggestPrefixes(visits, @"\\nas.protek.dk\", 8));

        // Case-insensitive deduplication and trailing-slash normalization
        var dup = new[]
        {
            new FolderVisit(@"\\NAS.protek.dk\software\", 5, 1),
            new FolderVisit(@"\\nas.protek.dk\software", 25, 2),
        };
        Assert.Equal(2, AddressBarEngine.SuggestPrefixes(dup, @"\\nas", 8).Count);
    }

    [Fact]
    public void PlainPlaceMayBeFile_CatchesUncBelowShareAndResolvedAliases()
    {
        Assert.True(AddressBarEngine.PlainPlaceMayBeFile(@"\\nas\share\file.txt", @"\\nas\share\file.txt"));
        Assert.True(AddressBarEngine.PlainPlaceMayBeFile(@"\\nas\share\dir\file.txt", "//nas/share/dir/file.txt"));
        Assert.True(AddressBarEngine.PlainPlaceMayBeFile(@"C:\work\notes.txt", @"@work\notes.txt"));

        Assert.False(AddressBarEngine.PlainPlaceMayBeFile(@"\\nas\share", @"\\nas\share"));
        Assert.False(AddressBarEngine.PlainPlaceMayBeFile(@"\\nas\share\", @"\\nas\share\"));
        Assert.False(AddressBarEngine.PlainPlaceMayBeFile(@"\\nas\share\dir\", @"\\nas\share\dir\"));
        Assert.False(AddressBarEngine.PlainPlaceMayBeFile(@"C:\work\dir\", @"@work\dir\"));
        Assert.False(AddressBarEngine.PlainPlaceMayBeFile("home", "home"));
    }

    [Fact]
    public void SecurityBoundary_NeverLaunchesFromCompletionOrPicker_AndRestrictsExecExts()
    {
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["work"] = @"C:\work" };

        var fromComp = AddressBarEngine.ClassifyInput(@"@work\notes.txt", aliases, fromCompletion: true, pickerOpen: false, addressCommandsEnabled: true, hasOpenDirectory: true);
        Assert.False(fromComp.CanProbeFileOrCommand);

        var fromPicker = AddressBarEngine.ClassifyInput(@"\\nas\share\file.txt", aliases, fromCompletion: false, pickerOpen: true, addressCommandsEnabled: true, hasOpenDirectory: true);
        Assert.False(fromPicker.CanProbeFileOrCommand);

        var directUnc = AddressBarEngine.ClassifyInput(@"\\nas\share\file.txt", aliases, fromCompletion: false, pickerOpen: false, addressCommandsEnabled: true, hasOpenDirectory: true);
        Assert.Equal(AddressResolutionKind.PotentialFile, directUnc.Kind);
        Assert.True(directUnc.CanProbeFileOrCommand);

        Assert.True(AddressBarEngine.IsAllowedCommandExtension("pwsh.exe"));
        Assert.True(AddressBarEngine.IsAllowedCommandExtension("build.cmd"));
        Assert.False(AddressBarEngine.IsAllowedCommandExtension("evil.vbs"));
        Assert.False(AddressBarEngine.IsAllowedCommandExtension("script.js"));
    }

    [Fact]
    public void TryResolveAllowedCommand_EnforcesExecExtsStrictly()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"se-cmd-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "evil.vbs"), "WScript.Echo 1");
            File.WriteAllText(Path.Combine(dir, "script.js"), "1+1");
            File.WriteAllText(Path.Combine(dir, "payload.ps1"), "Write-Host 1");
            File.WriteAllText(Path.Combine(dir, "tool.lnk"), "shortcut");
            File.WriteAllText(Path.Combine(dir, "mytool.cmd"), "@echo off");
            File.WriteAllText(Path.Combine(dir, "app.exe"), "MZ");

            // Disallowed extensions MUST always be rejected — even when present on disk
            Assert.False(AddressBarEngine.TryResolveAllowedCommand("evil.vbs", dir, out _, pathEnvOverride: dir));
            Assert.False(AddressBarEngine.TryResolveAllowedCommand("script.js", dir, out _, pathEnvOverride: dir));
            Assert.False(AddressBarEngine.TryResolveAllowedCommand("payload.ps1", dir, out _, pathEnvOverride: dir));
            Assert.False(AddressBarEngine.TryResolveAllowedCommand("tool.lnk", dir, out _, pathEnvOverride: dir));

            // Bare name must NOT match disallowed script extensions
            Assert.False(AddressBarEngine.TryResolveAllowedCommand("evil", dir, out _, pathEnvOverride: dir));
            Assert.False(AddressBarEngine.TryResolveAllowedCommand("script", dir, out _, pathEnvOverride: dir));

            // Allowed EXEC_EXTS resolve cleanly (both bare and explicit)
            Assert.True(AddressBarEngine.TryResolveAllowedCommand("mytool", dir, out string resolvedCmd, pathEnvOverride: ""));
            Assert.Equal(Path.Combine(dir, "mytool.cmd"), resolvedCmd);

            Assert.True(AddressBarEngine.TryResolveAllowedCommand("mytool.cmd", null, out string fromPath, pathEnvOverride: dir));
            Assert.Equal(Path.Combine(dir, "mytool.cmd"), fromPath);

            Assert.True(AddressBarEngine.TryResolveAllowedCommand("app.exe", dir, out string resolvedExe, pathEnvOverride: ""));
            Assert.Equal(Path.Combine(dir, "app.exe"), resolvedExe);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NormalizePath_HandlesSlashesAndPreservesVerbatimPrefix()
    {
        Assert.Equal(@"E:\a\b", AddressBarEngine.NormalizePath("e:/a//b"));
        Assert.Equal(@"D:\", AddressBarEngine.NormalizePath("d:"));
        Assert.Equal(@"\\nas\share", AddressBarEngine.NormalizePath("//nas/share"));
        Assert.Equal(@"C:\Users\me", AddressBarEngine.NormalizePath(@"\Users\me", 'C'));
        Assert.Equal(@"\\?\C:\very\long\path", AddressBarEngine.NormalizePath(@"\\?\C:\very\long\path"));
    }

    [Fact]
    public void ResolveCandidatePath_ExpandsQuotesUrisEnvHomeAliasesAndRelativePaths()
    {
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["docs"] = @"D:\Docs" };

        Assert.Equal(@"C:\My Folder\file.txt", AddressBarEngine.ResolveCandidatePath("\"C:\\My Folder\\file.txt\"", @"C:\Work", aliases));
        Assert.Equal(@"C:\Temp\a b.txt", AddressBarEngine.ResolveCandidatePath("file:///C:/Temp/a%20b.txt", @"C:\Work", aliases));
        Assert.Equal(@"D:\Docs\spec.md", AddressBarEngine.ResolveCandidatePath(@"@docs\spec.md", @"C:\Work", aliases));
        Assert.Equal(@"C:\Work\PLAN.md", AddressBarEngine.ResolveCandidatePath("PLAN.md", @"C:\Work", aliases));
        Assert.Equal(@"C:\Work\src\App", AddressBarEngine.ResolveCandidatePath(@"src\App", @"C:\Work", aliases));
        Assert.Equal(@"C:\Other", AddressBarEngine.ResolveCandidatePath(@"..\Other", @"C:\Work", aliases));

        string tempExpanded = AddressBarEngine.ResolveCandidatePath("%TEMP%", @"C:\Work", aliases);
        Assert.False(tempExpanded.Contains('%'));

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            Assert.Equal(Path.Combine(home, "Downloads"), AddressBarEngine.ResolveCandidatePath(@"~\Downloads", @"C:\Work", aliases));
        }
    }

    [Fact]
    public void BuildBreadcrumbs_SplitsDriveUncAndPosixPaths()
    {
        var rootCrumbs = AddressBarEngine.BuildBreadcrumbs(@"C:\");
        Assert.Single(rootCrumbs);
        Assert.Equal(("C:", @"C:\"), (rootCrumbs[0].Label, rootCrumbs[0].FullPath));

        var local = AddressBarEngine.BuildBreadcrumbs(@"C:\dev\MyProj");
        Assert.Equal(3, local.Count);
        Assert.Equal(("C:", @"C:\"), (local[0].Label, local[0].FullPath));
        Assert.Equal(("dev", @"C:\dev"), (local[1].Label, local[1].FullPath));
        Assert.Equal(("MyProj", @"C:\dev\MyProj"), (local[2].Label, local[2].FullPath));

        var unc = AddressBarEngine.BuildBreadcrumbs(@"\\nas.protek.dk\software\Install");
        Assert.Equal(3, unc.Count);
        Assert.Equal((@"\\nas.protek.dk", @"\\nas.protek.dk"), (unc[0].Label, unc[0].FullPath));
        Assert.Equal(("software", @"\\nas.protek.dk\software"), (unc[1].Label, unc[1].FullPath));
        Assert.Equal(("Install", @"\\nas.protek.dk\software\Install"), (unc[2].Label, unc[2].FullPath));

        var posix = AddressBarEngine.BuildBreadcrumbs("/usr/local/bin");
        Assert.Equal(4, posix.Count);
        Assert.Equal(("/", "/"), (posix[0].Label, posix[0].FullPath));
        Assert.Equal(("usr", "/usr"), (posix[1].Label, posix[1].FullPath));
        Assert.Equal(("local", "/usr/local"), (posix[2].Label, posix[2].FullPath));
        Assert.Equal(("bin", "/usr/local/bin"), (posix[3].Label, posix[3].FullPath));
    }
}
