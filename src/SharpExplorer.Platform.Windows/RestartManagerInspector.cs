using System.Runtime.InteropServices;

namespace SharpExplorer.Platform.Windows;

public sealed record LockingProcessInfo(int ProcessId, string AppName, bool IsRestartable);

/// <summary>
/// Windows Restart Manager (`RmGetList`) file-lock inspector with timeout guard and process grouping
/// for the actionable "File In Use" dialog.
/// </summary>
public static partial class RestartManagerInspector
{
    private const int ERROR_MORE_DATA = 234;
    private const int RmRebootReasonNone = 0;

    public static async Task<IReadOnlyList<LockingProcessInfo>> FindLockingProcessesAsync(
        IReadOnlyList<string> filePaths,
        TimeSpan? timeout = null)
    {
        if (!OperatingSystem.IsWindows() || filePaths.Count == 0)
            return [];

        var limit = timeout ?? TimeSpan.FromSeconds(2);
        try
        {
            return await Task.Run(() => QueryRestartManager(filePaths)).WaitAsync(limit).ConfigureAwait(false);
        }
        catch
        {
            return [];
        }
    }

    private static List<LockingProcessInfo> QueryRestartManager(IReadOnlyList<string> filePaths)
    {
        var grouped = new Dictionary<int, LockingProcessInfo>();
        string sessionKey = Guid.NewGuid().ToString("N");
        int res = RmStartSession(out uint sessionHandle, 0, sessionKey);
        if (res != 0) return [];

        try
        {
            string[] resources = [.. filePaths.Where(File.Exists)];
            if (resources.Length == 0) return [];

            res = RmRegisterResources(sessionHandle, (uint)resources.Length, resources, 0, null, 0, null);
            if (res != 0)
            {
                // Single-file fallback if batch query fails on a protected path
                foreach (var r in resources)
                {
                    if (RmRegisterResources(sessionHandle, 1, [r], 0, null, 0, null) == 0)
                        CollectList(sessionHandle, grouped);
                }
                return [.. grouped.Values];
            }

            CollectList(sessionHandle, grouped);
        }
        finally
        {
            RmEndSession(sessionHandle);
        }

        return [.. grouped.Values];
    }

    private static void CollectList(uint sessionHandle, Dictionary<int, LockingProcessInfo> grouped)
    {
        uint needed = 0;
        uint count = 0;
        uint reason = RmRebootReasonNone;
        int res = RmGetList(sessionHandle, out needed, ref count, null, ref reason);
        if (res != ERROR_MORE_DATA || needed == 0) return;

        var infos = new RM_PROCESS_INFO[needed];
        count = needed;
        res = RmGetList(sessionHandle, out needed, ref count, infos, ref reason);
        if (res != 0) return;

        for (int i = 0; i < count; i++)
        {
            int pid = infos[i].Process.dwProcessId;
            string name = ExtractFixedString(infos[i].strAppName);
            if (string.IsNullOrWhiteSpace(name)) name = $"Process #{pid}";
            grouped[pid] = new LockingProcessInfo(pid, name, infos[i].bRestartable);
        }
    }

    private static unsafe string ExtractFixedString(char[] chars)
    {
        int len = Array.IndexOf(chars, '\0');
        return len < 0 ? new string(chars) : new string(chars, 0, len);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public char[] strAppName;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public char[] strServiceShortName;
        public uint ApplicationType;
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
        string[] rgsFilenames,
        uint nApplications,
        RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
        ref uint lpdwRebootReasons);
}
