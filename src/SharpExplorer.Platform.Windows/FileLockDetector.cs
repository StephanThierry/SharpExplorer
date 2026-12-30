using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpExplorer.Core.Operations;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// Uses the Windows Restart Manager API (rstrtmgr.dll) to detect which processes hold open handles
/// to locked files or files inside locked folders, and optionally terminate them (Unlocker-style).
/// </summary>
public static class FileLockDetector
{
    private const int RmRebootReasonNone = 0;
    private const int CchRmMaxAppName = 255;
    private const int CchRmMaxSvcName = 63;
    private const int ErrorMoreData = 234;
    private const int MaxCandidateFiles = 256;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    private enum RM_APP_TYPE
    {
        RmUnknownApp = 0,
        RmMainWindow = 1,
        RmOtherWindow = 2,
        RmService = 3,
        RmExplorer = 4,
        RmConsole = 5,
        RmCritical = 1000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxAppName + 1)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchRmMaxSvcName + 1)]
        public string strServiceShortName;
        public RM_APP_TYPE ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint pSessionHandle,
        uint nFiles,
        string[]? rgsFileNames,
        uint nApplications,
        [In] RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
        ref uint lpdwRebootReasons);

    /// <summary>
    /// Extracts existing file paths from failed-item messages and/or source paths (including files
    /// inside failed directories) and queries Windows Restart Manager for locking processes.
    /// </summary>
    public static List<LockedFileProcess> FindLockingProcesses(
        IReadOnlyList<string> failedItems,
        IReadOnlyList<string>? fallbackSources = null)
    {
        var files = CollectCandidateFiles(failedItems, fallbackSources);
        if (files.Count == 0)
            return [];

        return QueryRestartManager(files);
    }

    public static bool TryKillProcesses(IEnumerable<int> pids, out int killedCount, out string? error)
    {
        killedCount = 0;
        error = null;
        int selfPid = Environment.ProcessId;
        var errors = new List<string>();

        foreach (int pid in pids.Distinct())
        {
            if (pid <= 4 || pid == selfPid) continue;
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.HasExited) continue;
                proc.Kill(entireProcessTree: false);
                proc.WaitForExit(1500);
                killedCount++;
            }
            catch (ArgumentException)
            {
                // Process already exited
            }
            catch (Exception ex)
            {
                errors.Add($"PID {pid}: {ex.Message}");
            }
        }

        if (errors.Count > 0)
            error = string.Join("; ", errors);
        return killedCount > 0 || errors.Count == 0;
    }

    private static List<string> CollectCandidateFiles(
        IReadOnlyList<string> failedItems,
        IReadOnlyList<string>? fallbackSources)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();

        void AddPathOrChildren(string raw)
        {
            if (files.Count >= MaxCandidateFiles || string.IsNullOrWhiteSpace(raw)) return;
            string path = ExtractPath(raw);
            if (string.IsNullOrWhiteSpace(path)) return;

            if (File.Exists(path))
            {
                if (seen.Add(path))
                    files.Add(path);
                return;
            }

            if (Directory.Exists(path))
            {
                try
                {
                    var opts = new EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true,
                        AttributesToSkip = FileAttributes.ReparsePoint
                    };
                    foreach (var f in Directory.EnumerateFiles(path, "*", opts))
                    {
                        if (seen.Add(f))
                            files.Add(f);
                        if (files.Count >= MaxCandidateFiles) break;
                    }
                }
                catch { }
            }
        }

        for (int i = 0; i < failedItems.Count; i++)
            AddPathOrChildren(failedItems[i]);

        if (files.Count == 0 && fallbackSources is not null)
        {
            for (int i = 0; i < fallbackSources.Count; i++)
                AddPathOrChildren(fallbackSources[i]);
        }

        return files;
    }

    private static string ExtractPath(string raw)
    {
        string trimmed = raw.Trim();
        if (File.Exists(trimmed) || Directory.Exists(trimmed))
            return trimmed;

        // Typical format: "D:\path\file.mp4: The process cannot access..."
        int searchFrom = trimmed.Length >= 2 && trimmed[1] == ':' ? 2 : 0;
        int colon = trimmed.IndexOf(": ", searchFrom, StringComparison.Ordinal);
        if (colon > 0)
        {
            string prefix = trimmed[..colon].Trim();
            if (File.Exists(prefix) || Directory.Exists(prefix))
                return prefix;
        }

        // Also handle "path (reason)"
        int paren = trimmed.IndexOf(" (", StringComparison.Ordinal);
        if (paren > 0)
        {
            string prefix = trimmed[..paren].Trim();
            if (File.Exists(prefix) || Directory.Exists(prefix))
                return prefix;
        }

        return trimmed;
    }

    private static List<LockedFileProcess> QueryRestartManager(List<string> files)
    {
        var results = new List<LockedFileProcess>();
        string sessionKey = Guid.NewGuid().ToString("N");
        int res = RmStartSession(out uint handle, 0, sessionKey);
        if (res != 0)
            return results;

        try
        {
            string[] fileArray = files.ToArray();
            res = RmRegisterResources(handle, (uint)fileArray.Length, fileArray, 0, null, 0, null);
            if (res != 0)
                return results;

            uint pnProcInfoNeeded = 0;
            uint pnProcInfo = 0;
            uint lpdwRebootReasons = RmRebootReasonNone;

            res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, null, ref lpdwRebootReasons);
            if (res == ErrorMoreData && pnProcInfoNeeded > 0)
            {
                var procInfo = new RM_PROCESS_INFO[pnProcInfoNeeded];
                pnProcInfo = pnProcInfoNeeded;
                res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, procInfo, ref lpdwRebootReasons);
                if (res == 0)
                {
                    int selfPid = Environment.ProcessId;
                    var seenPids = new HashSet<int>();
                    string samplePath = files[0];

                    for (int i = 0; i < pnProcInfo; i++)
                    {
                        int pid = procInfo[i].Process.dwProcessId;
                        if (pid <= 4 || pid == selfPid || !seenPids.Add(pid))
                            continue;

                        string procName = "";
                        try
                        {
                            using var p = Process.GetProcessById(pid);
                            procName = p.ProcessName + ".exe";
                        }
                        catch
                        {
                            procName = procInfo[i].strServiceShortName ?? "";
                        }

                        string appName = string.IsNullOrWhiteSpace(procInfo[i].strAppName)
                            ? (string.IsNullOrWhiteSpace(procName) ? $"PID {pid}" : procName)
                            : procInfo[i].strAppName.Trim();

                        results.Add(new LockedFileProcess(pid, procName, appName, samplePath));
                    }
                }
            }
        }
        finally
        {
            RmEndSession(handle);
        }

        return results;
    }
}
