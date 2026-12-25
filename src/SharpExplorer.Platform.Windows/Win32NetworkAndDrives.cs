using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpExplorer.Core.Model;
using SharpExplorer.Platform.Abstractions;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// Enumerates SMB disk shares on a server via `NetShareEnum` (level 1) without calling `connect_ipc`,
/// excluding printer/IPC/device/special shares so address-bar typing never triggers a credential dialog.
/// </summary>
public sealed partial class Win32NetworkShareEnumerator : INetworkShareEnumerator
{
    private const uint STYPE_MASK = 0x0FFFFFFF;
    private const uint STYPE_DISKTREE = 0;
    private const uint STYPE_SPECIAL = 0x80000000;
    private const uint ERROR_MORE_DATA = 234;
    private const uint MAX_PREFERRED_LENGTH = 0xFFFFFFFF;

    public Task<IReadOnlyList<string>> ListDiskSharesAsync(string server, CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            if (string.IsNullOrWhiteSpace(server) || cancellationToken.IsCancellationRequested)
                return [];

            string target = server.StartsWith(@"\\", StringComparison.Ordinal) ? server : @"\\" + server;
            var shares = new List<string>();
            uint resumeHandle = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                uint status = NetShareEnum(target, 1, out nint bufPtr, MAX_PREFERRED_LENGTH, out uint entriesRead, out _, ref resumeHandle);
                try
                {
                    if (status != 0 && status != ERROR_MORE_DATA)
                        break;

                    if (bufPtr != nint.Zero && entriesRead > 0)
                    {
                        int structSize = Marshal.SizeOf<SHARE_INFO_1>();
                        for (uint i = 0; i < entriesRead; i++)
                        {
                            var info = Marshal.PtrToStructure<SHARE_INFO_1>(bufPtr + (nint)(i * structSize));
                            bool isSpecial = (info.shi1_type & STYPE_SPECIAL) != 0;
                            uint baseType = info.shi1_type & STYPE_MASK;
                            if (!isSpecial && baseType == STYPE_DISKTREE && info.shi1_netname != nint.Zero)
                            {
                                string? name = Marshal.PtrToStringUni(info.shi1_netname);
                                if (!string.IsNullOrWhiteSpace(name))
                                    shares.Add(name);
                            }
                        }
                    }

                    if (status != ERROR_MORE_DATA)
                        break;
                }
                finally
                {
                    if (bufPtr != nint.Zero)
                        NetApiBufferFree(bufPtr);
                }
            }

            shares.Sort(StringComparer.OrdinalIgnoreCase);
            return shares;
        }, cancellationToken);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHARE_INFO_1
    {
        public nint shi1_netname;
        public uint shi1_type;
        public nint shi1_remark;
    }

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetShareEnum(
        string servername,
        uint level,
        out nint bufptr,
        uint prefmaxlen,
        out uint entriesread,
        out uint totalentries,
        ref uint resume_handle);

    [LibraryImport("netapi32.dll")]
    private static partial uint NetApiBufferFree(nint buffer);
}

/// <summary>
/// Parallel Windows drive discovery with a 400 ms per-drive timeout for network drives so
/// offline mapped shares never block sidebar updates.
/// </summary>
public sealed partial class Win32DriveProvider : IDriveProvider
{
    private const int NetworkDriveProbeTimeoutMs = 400;

    /// <summary>Formats `\\server\share` as `share (\\server)` for readable sidebar labels.</summary>
    public static string FormatNetworkShareLabel(string uncPath)
    {
        if (string.IsNullOrWhiteSpace(uncPath)) return "";
        string trimmed = uncPath.Replace('/', '\\').TrimEnd('\\');
        if (!trimmed.StartsWith(@"\\", StringComparison.Ordinal)) return trimmed;
        string rest = trimmed[2..];
        int sep = rest.IndexOf('\\');
        if (sep <= 0 || sep >= rest.Length - 1) return trimmed;
        string server = rest[..sep];
        string share = rest[(sep + 1)..];
        return $"{share} (\\\\{server})";
    }

    private static string? TryGetMappedNetworkShare(char letter)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            string local = $"{char.ToUpperInvariant(letter)}:";
            int len = 512;
            char[] buf = new char[len];
            uint rc = WNetGetConnectionW(local, buf, ref len);
            if (rc == 0)
            {
                int nullIdx = Array.IndexOf(buf, '\0');
                string raw = nullIdx >= 0 ? new string(buf, 0, nullIdx) : new string(buf);
                return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
            }
        }
        catch
        {
            // Ignore when disconnected or unsupported
        }
        return null;
    }

    [LibraryImport("mpr.dll", EntryPoint = "WNetGetConnectionW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint WNetGetConnectionW(string lpLocalName, [Out] char[] lpRemoteName, ref int lpnLength);

    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    private const uint StorageDeviceSeekPenaltyProperty = 7;
    private const uint PropertyStandardQuery = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_PROPERTY_QUERY
    {
        public uint PropertyId;
        public uint QueryType;
        public uint AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_SEEK_PENALTY_DESCRIPTOR
    {
        public uint Version;
        public uint Size;
        public byte IncursSeekPenalty;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        nint lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        nint hTemplateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(
        nint hDevice,
        uint dwIoControlCode,
        STORAGE_PROPERTY_QUERY* lpInBuffer,
        uint nInBufferSize,
        DEVICE_SEEK_PENALTY_DESCRIPTOR* lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        nint lpOverlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    /// <summary>
    /// Queries Windows `IOCTL_STORAGE_QUERY_PROPERTY` (`StorageDeviceSeekPenaltyProperty`)
    /// with zero access rights (no admin needed). Returns `true` for magnetic HDDs,
    /// `false` for SSD/NVMe, or `null` when unavailable.
    /// </summary>
    private static unsafe bool? TryDetectIsHdd(char letter)
    {
        if (!OperatingSystem.IsWindows()) return null;
        nint handle = new(-1);
        try
        {
            string devicePath = $@"\\.\{char.ToUpperInvariant(letter)}:";
            handle = CreateFileW(devicePath, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, nint.Zero, OPEN_EXISTING, 0, nint.Zero);
            if (handle == new nint(-1) || handle == nint.Zero)
                return null;

            STORAGE_PROPERTY_QUERY query = new()
            {
                PropertyId = StorageDeviceSeekPenaltyProperty,
                QueryType = PropertyStandardQuery,
                AdditionalParameters = 0,
            };
            DEVICE_SEEK_PENALTY_DESCRIPTOR desc = default;

            bool ok = DeviceIoControl(
                handle,
                IOCTL_STORAGE_QUERY_PROPERTY,
                &query,
                (uint)sizeof(STORAGE_PROPERTY_QUERY),
                &desc,
                (uint)sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR),
                out uint returned,
                nint.Zero);

            if (ok && returned >= (uint)sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR))
                return desc.IncursSeekPenalty != 0;
        }
        catch
        {
            // Ignore when device does not support seek-penalty queries
        }
        finally
        {
            if (handle != new nint(-1) && handle != nint.Zero)
                CloseHandle(handle);
        }
        return null;
    }

    public async Task<IReadOnlyList<DriveModel>> GetDrivesAsync(CancellationToken cancellationToken)
    {
        var rawDrives = DriveInfo.GetDrives();
        var tasks = new Task<DriveModel>[rawDrives.Length];
        for (int i = 0; i < rawDrives.Length; i++)
        {
            var d = rawDrives[i];
            tasks[i] = ProbeDriveAsync(d, cancellationToken);
        }

        var models = await Task.WhenAll(tasks).ConfigureAwait(false);
        return models;
    }

    private static async Task<DriveModel> ProbeDriveAsync(DriveInfo d, CancellationToken ct)
    {
        char letter = d.Name.Length > 0 ? char.ToUpperInvariant(d.Name[0]) : '?';
        DriveKind kind = d.DriveType switch
        {
            DriveType.Fixed => DriveKind.Fixed,
            DriveType.Removable => DriveKind.Removable,
            DriveType.Network => DriveKind.Network,
            DriveType.CDRom => DriveKind.Optical,
            DriveType.Ram => DriveKind.RamDisk,
            _ => DriveKind.Unknown,
        };

        string? networkLabel = kind == DriveKind.Network && TryGetMappedNetworkShare(letter) is { } unc
            ? FormatNetworkShareLabel(unc)
            : null;

        var probeTask = Task.Run(() =>
        {
            try
            {
                if (!d.IsReady)
                    return new DriveModel(letter, d.Name, networkLabel ?? "", "", 0, 0, kind, NoMedia: true);

                string label = !string.IsNullOrWhiteSpace(networkLabel) ? networkLabel : (d.VolumeLabel ?? "");
                string fs = d.DriveFormat ?? "";
                ulong total = (ulong)Math.Max(0, d.TotalSize);
                ulong free = (ulong)Math.Max(0, d.AvailableFreeSpace);
                bool? isHdd = kind is DriveKind.Fixed or DriveKind.External or DriveKind.Removable
                    ? TryDetectIsHdd(letter)
                    : null;
                return new DriveModel(letter, d.Name, label, fs, total, free, kind, IsHdd: isHdd);
            }
            catch
            {
                return new DriveModel(letter, d.Name, networkLabel ?? "", "", 0, 0, kind, NoMedia: true);
            }
        }, ct);

        if (kind == DriveKind.Network)
        {
            var completed = await Task.WhenAny(probeTask, Task.Delay(NetworkDriveProbeTimeoutMs, ct)).ConfigureAwait(false);
            if (completed != probeTask)
                return new DriveModel(letter, d.Name, networkLabel ?? "Network Drive", "", 0, 0, kind, NoMedia: true);
        }

        return await probeTask.ConfigureAwait(false);
    }
}

public sealed partial class Win32ShellLauncher : IShellLauncher
{
    private const uint SHOP_FILEPATH = 0x00000002u;

    [LibraryImport("shell32.dll", EntryPoint = "SHObjectProperties", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SHObjectProperties(
        nint hwnd,
        uint shopObjectType,
        string pszObjectName,
        string? pszPropertyPage);

    public bool OpenWithDefaultApp(string path, out string? error)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool RunCommand(string fileName, string arguments, string workingDirectory, out string? error)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory,
                UseShellExecute = true,
            });
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool ShowProperties(string path, nint ownerHwnd, out string? error)
    {
        if (!OperatingSystem.IsWindows())
        {
            error = "Native Windows properties dialog is not available on this platform.";
            return false;
        }
        try
        {
            bool ok = SHObjectProperties(ownerHwnd, SHOP_FILEPATH, path, null);
            error = ok ? null : "Windows could not open the properties dialog for this item.";
            return ok;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool RevealInFileManager(string path, out string? error)
    {
        try
        {
            string trimmed = path.TrimEnd('\\', '/');
            string? root = Path.GetPathRoot(path)?.TrimEnd('\\', '/');
            bool isDriveRoot = !string.IsNullOrEmpty(root)
                && string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase);

            string args = !isDriveRoot && (File.Exists(path) || Directory.Exists(path))
                ? $"/select,\"{path}\""
                : $"\"{path}\"";

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = args,
                UseShellExecute = true,
            });
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool OpenTerminal(string directoryPath, out string? error)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"-d \"{directoryPath}\"",
                WorkingDirectory = directoryPath,
                UseShellExecute = true,
            });
            error = null;
            return true;
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    WorkingDirectory = directoryPath,
                    UseShellExecute = true,
                });
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}

public sealed class WindowsPlatformServices : IPlatformServices
{
    public WindowsPlatformServices()
    {
        NetworkShares = new Win32NetworkShareEnumerator();
        FileEnumerator = new Win32FileEnumerator(NetworkShares);
        Drives = new Win32DriveProvider();
        Launcher = new Win32ShellLauncher();
    }

    public IFileEnumerator FileEnumerator { get; }
    public INetworkShareEnumerator NetworkShares { get; }
    public IDriveProvider Drives { get; }
    public IShellLauncher Launcher { get; }
}
