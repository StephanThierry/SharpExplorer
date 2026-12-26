using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// NativeAOT-safe Win32 Drag-and-Drop helpers:
/// - Swapped-button-aware mouse button detection (`SM_SWAPBUTTON`) for right-drag detection during OLE DragOver.
/// - Orphaned `SysDragImage` cleanup so cancelled drags never leave ghost drag images floating on screen.
/// - Direct COM vtable `.lnk` shortcut creation (`IShellLinkW` + `IPersistFile`) with zero reflection.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class Win32DragDropHelper
{
    private const int SM_SWAPBUTTON = 23;
    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;
    private const int SW_HIDE = 0;
    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const uint COINIT_APARTMENTTHREADED = 0x2;
    private const int RPC_E_CHANGED_MODE = unchecked((int)0x80010106);
    private const uint CLSCTX_INPROC_SERVER = 1;

    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid IidIShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid IidIPersistFile = new("0000010B-0000-0000-C000-000000000046");

    private static int _sweepPid;
    private static int _sweepHiddenCount;

    public static bool IsLogicalLeftMouseButtonDown()
    {
        bool swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
        int vk = swapped ? VK_RBUTTON : VK_LBUTTON;
        return (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    public static bool IsLogicalRightMouseButtonDown()
    {
        bool swapped = GetSystemMetrics(SM_SWAPBUTTON) != 0;
        int vk = swapped ? VK_LBUTTON : VK_RBUTTON;
        return (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    /// <summary>Returns the Windows Explorer slow-double-click inline rename delay (double-click time + 50 ms).</summary>
    public static int GetSlowRenameDelayMs()
    {
        try
        {
            uint dblMs = GetDoubleClickTime();
            return dblMs == 0 ? 550 : Math.Clamp((int)dblMs + 50, 350, 900);
        }
        catch
        {
            return 550;
        }
    }

    /// <summary>Returns false when Windows client-area animations (reduced motion) are disabled.</summary>
    public static bool AreClientAreaAnimationsEnabled()
    {
        try
        {
            return !SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, out int enabled, 0) || enabled != 0;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Hides any visible `SysDragImage` window owned by this process left behind after a drag ends.</summary>
    public static unsafe int SweepOrphanedDragImages()
    {
        try
        {
            Volatile.Write(ref _sweepPid, Environment.ProcessId);
            Volatile.Write(ref _sweepHiddenCount, 0);
            EnumWindows(&EnumDragImageProc, nint.Zero);
            return Volatile.Read(ref _sweepHiddenCount);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe int EnumDragImageProc(nint hwnd, nint lParam)
    {
        uint pid = 0;
        GetWindowThreadProcessId(hwnd, &pid);
        if (pid == (uint)Volatile.Read(ref _sweepPid) && IsWindowVisible(hwnd) != 0)
        {
            char* buf = stackalloc char[32];
            int len = GetClassNameW(hwnd, buf, 32);
            if (len == 12 && new ReadOnlySpan<char>(buf, len).SequenceEqual("SysDragImage"))
            {
                ShowWindow(hwnd, SW_HIDE);
                Interlocked.Increment(ref _sweepHiddenCount);
            }
        }
        return 1;
    }

    /// <summary>Computes a unique Windows shortcut filename (`Name - Shortcut.lnk`, `(2)`, etc.).</summary>
    public static string MakeUniqueShortcutPath(string destDir, string sourcePath)
    {
        string trimmed = sourcePath.TrimEnd('\\', '/');
        bool isDir = Directory.Exists(trimmed);
        string baseName = isDir
            ? Path.GetFileName(trimmed)
            : Path.GetFileNameWithoutExtension(trimmed);

        if (string.IsNullOrWhiteSpace(baseName))
            baseName = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "Item";

        string candidate = Path.Combine(destDir, $"{baseName} - Shortcut.lnk");
        if (!Path.Exists(candidate))
            return candidate;

        for (int i = 2; i < 10_000; i++)
        {
            candidate = Path.Combine(destDir, $"{baseName} - Shortcut ({i}).lnk");
            if (!Path.Exists(candidate))
                return candidate;
        }
        return Path.Combine(destDir, $"{baseName} - Shortcut ({Guid.NewGuid():N}).lnk");
    }

    /// <summary>Creates a real Windows `.lnk` shortcut using NativeAOT-safe COM vtable calls.</summary>
    public static unsafe bool CreateShortcut(string targetPath, string shortcutPath, out string? error)
    {
        error = null;
        int initHr = CoInitializeEx(nint.Zero, COINIT_APARTMENTTHREADED);
        bool uninit = initHr >= 0;
        if (initHr < 0 && initHr != RPC_E_CHANGED_MODE)
        {
            error = $"COM initialization failed (0x{initHr:X8}).";
            return false;
        }

        nint shellLinkPtr = nint.Zero;
        nint persistFilePtr = nint.Zero;
        try
        {
            Guid clsid = ClsidShellLink;
            Guid iidLink = IidIShellLinkW;
            int hr = CoCreateInstance(&clsid, nint.Zero, CLSCTX_INPROC_SERVER, &iidLink, &shellLinkPtr);
            if (hr < 0 || shellLinkPtr == nint.Zero)
            {
                error = $"Failed to create ShellLink object (0x{hr:X8}).";
                return false;
            }

            nint* linkVtbl = *(nint**)shellLinkPtr;

            // IShellLinkW::SetPath (slot 20)
            var setPath = (delegate* unmanaged[Stdcall]<nint, char*, int>)linkVtbl[20];
            fixed (char* pTarget = targetPath)
            {
                hr = setPath(shellLinkPtr, pTarget);
                if (hr < 0)
                {
                    error = $"IShellLinkW.SetPath failed (0x{hr:X8}).";
                    return false;
                }
            }

            // IShellLinkW::SetWorkingDirectory (slot 9)
            string? workDir = Directory.Exists(targetPath)
                ? targetPath
                : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(workDir))
            {
                var setWorkDir = (delegate* unmanaged[Stdcall]<nint, char*, int>)linkVtbl[9];
                fixed (char* pWorkDir = workDir)
                {
                    setWorkDir(shellLinkPtr, pWorkDir);
                }
            }

            // IUnknown::QueryInterface (slot 0) -> IPersistFile
            Guid iidPersist = IidIPersistFile;
            var queryInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)linkVtbl[0];
            hr = queryInterface(shellLinkPtr, &iidPersist, &persistFilePtr);
            if (hr < 0 || persistFilePtr == nint.Zero)
            {
                error = $"QueryInterface(IPersistFile) failed (0x{hr:X8}).";
                return false;
            }

            // IPersistFile::Save (slot 6)
            nint* persistVtbl = *(nint**)persistFilePtr;
            var save = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)persistVtbl[6];
            fixed (char* pShortcut = shortcutPath)
            {
                hr = save(persistFilePtr, pShortcut, 1);
                if (hr < 0)
                {
                    error = $"IPersistFile.Save failed (0x{hr:X8}).";
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (persistFilePtr != nint.Zero)
            {
                nint* vtbl = *(nint**)persistFilePtr;
                var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
                release(persistFilePtr);
            }
            if (shellLinkPtr != nint.Zero)
            {
                nint* vtbl = *(nint**)shellLinkPtr;
                var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
                release(shellLinkPtr);
            }
            if (uninit)
                CoUninitialize();
        }
    }

    /// <summary>Gets the current cursor position in screen coordinates.</summary>
    public static bool TryGetCursorScreenPosition(out int x, out int y)
    {
        try
        {
            if (GetCursorPos(out POINT pt))
            {
                x = pt.X;
                y = pt.Y;
                return true;
            }
        }
        catch
        {
            // Ignore cursor query failure
        }
        x = 0;
        y = 0;
        return false;
    }

    /// <summary>
    /// Marks a floating overlay window click-through, non-activating, tool-window, and topmost
    /// so mouse/OLE drag hit-testing passes directly through to the drop target underneath.
    /// </summary>
    public static void MakeClickThroughTopMostOverlay(nint hwnd)
    {
        if (hwnd == nint.Zero) return;
        try
        {
            const int extraFlags = WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            if (nint.Size == 8)
            {
                nint exStyle = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
                SetWindowLongPtrW(hwnd, GWL_EXSTYLE, exStyle | extraFlags);
            }
            else
            {
                int exStyle = GetWindowLongW(hwnd, GWL_EXSTYLE);
                SetWindowLongW(hwnd, GWL_EXSTYLE, exStyle | extraFlags);
            }
            SetWindowPos(hwnd, new nint(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        catch
        {
            // Best-effort overlay flags
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static partial int GetWindowLongW(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static partial int SetWindowLongW(nint hWnd, int nIndex, int dwNewLong);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll")]
    private static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfoW(uint uiAction, uint uiParam, out int pvParam, uint fWinIni);

    [LibraryImport("user32.dll")]
    private static unsafe partial int EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> lpEnumFunc, nint lParam);

    [LibraryImport("user32.dll")]
    private static unsafe partial uint GetWindowThreadProcessId(nint hWnd, uint* lpdwProcessId);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetClassNameW(nint hWnd, char* lpClassName, int nMaxCount);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint dwClsContext, Guid* riid, nint* ppv);
}
