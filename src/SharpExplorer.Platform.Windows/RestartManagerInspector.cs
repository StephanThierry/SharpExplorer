using System.Runtime.InteropServices;

namespace SharpExplorer.Platform.Windows;

public sealed record LockingProcessInfo(int ProcessId, string AppName, bool IsRestartable);

/// <summary>
/// NativeAOT-safe Windows Restart Manager (`RmGetList`) file-lock inspector using `[LibraryImport]`
/// and fixed unsafe buffers (zero legacy `[DllImport]` / `ByValArray` reflection hazards).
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

    private static unsafe List<LockingProcessInfo> QueryRestartManager(IReadOnlyList<string> filePaths)
    {
        var grouped = new Dictionary<int, LockingProcessInfo>();
        string sessionKey = Guid.NewGuid().ToString("N");
        uint sessionHandle = 0;
        int res;
        fixed (char* pKey = sessionKey)
        {
            res = RmStartSession(&sessionHandle, 0, pKey);
        }
        if (res != 0) return [];

        try
        {
            string[] resources = [.. filePaths.Where(File.Exists)];
            if (resources.Length == 0) return [];

            res = RegisterFiles(sessionHandle, resources);
            if (res != 0)
            {
                // Single-file fallback if batch query fails on a protected path
                foreach (var r in resources)
                {
                    if (RegisterFiles(sessionHandle, [r]) == 0)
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

    private static unsafe int RegisterFiles(uint sessionHandle, string[] files)
    {
        var handles = new GCHandle[files.Length];
        nint* ptrs = stackalloc nint[files.Length];
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                handles[i] = GCHandle.Alloc(files[i], GCHandleType.Pinned);
                ptrs[i] = handles[i].AddrOfPinnedObject();
            }
            return RmRegisterResources(sessionHandle, (uint)files.Length, ptrs, 0, null, 0, null);
        }
        finally
        {
            for (int i = 0; i < handles.Length; i++)
            {
                if (handles[i].IsAllocated)
                    handles[i].Free();
            }
        }
    }

    private static unsafe void CollectList(uint sessionHandle, Dictionary<int, LockingProcessInfo> grouped)
    {
        uint needed = 0;
        uint count = 0;
        uint reason = RmRebootReasonNone;
        int res = RmGetList(sessionHandle, &needed, &count, null, &reason);
        if (res != ERROR_MORE_DATA || needed == 0) return;

        var infos = new RM_PROCESS_INFO[needed];
        count = needed;
        fixed (RM_PROCESS_INFO* pInfos = infos)
        {
            res = RmGetList(sessionHandle, &needed, &count, pInfos, &reason);
            if (res != 0) return;

            for (int i = 0; i < count; i++)
            {
                int pid = pInfos[i].Process.dwProcessId;
                string name = ReadFixedString(pInfos[i].strAppName, 256);
                if (string.IsNullOrWhiteSpace(name)) name = $"Process #{pid}";
                grouped[pid] = new LockingProcessInfo(pid, name, pInfos[i].bRestartable != 0);
            }
        }
    }

    private static unsafe string ReadFixedString(char* ptr, int maxLen)
    {
        int len = 0;
        while (len < maxLen && ptr[len] != '\0')
            len++;
        return new string(ptr, 0, len);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public RM_FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        public fixed char strAppName[256];
        public fixed char strServiceShortName[64];
        public uint ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        public int bRestartable;
    }

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmStartSession(uint* pSessionHandle, int dwSessionFlags, char* strSessionKey);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmEndSession(uint pSessionHandle);

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmRegisterResources(
        uint pSessionHandle,
        uint nFiles,
        nint* rgsFilenames,
        uint nApplications,
        RM_UNIQUE_PROCESS* rgApplications,
        uint nServices,
        nint* rgsServiceNames);

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmGetList(
        uint dwSessionHandle,
        uint* pnProcInfoNeeded,
        uint* pnProcInfo,
        RM_PROCESS_INFO* rgAffectedApps,
        uint* lpdwRebootReasons);
}
