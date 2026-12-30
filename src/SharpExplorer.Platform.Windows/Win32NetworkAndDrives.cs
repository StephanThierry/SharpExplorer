using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using SharpExplorer.Core.Model;
using SharpExplorer.Core.Operations;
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
/// Kinds of Windows `WM_DEVICECHANGE` notifications relevant to mounted drives and media.
/// </summary>
public enum DeviceChangeKind : byte
{
    None = 0,
    NodesChanged = 1,
    Arrival = 2,
    QueryRemove = 3,
    RemoveComplete = 4,
}

public readonly record struct DeviceChangeEvent(
    DeviceChangeKind Kind,
    uint VolumeMask,
    bool IsMediaChange,
    bool IsNetworkVolume);

/// <summary>
/// Parallel Windows drive discovery with a 400 ms per-drive timeout for network drives so
/// offline mapped shares never block sidebar updates, plus `WM_DEVICECHANGE` and drive-mask helpers.
/// </summary>
public sealed partial class Win32DriveProvider : IDriveProvider
{
    private const int NetworkDriveProbeTimeoutMs = 5000;
    private const int NetworkSmbTcpProbeTimeoutMs = 5000;
    private const uint WM_DEVICECHANGE = 0x0219;
    private const uint DBT_DEVNODES_CHANGED = 0x0007;
    private const uint DBT_DEVICEARRIVAL = 0x8000;
    private const uint DBT_DEVICEQUERYREMOVE = 0x8001;
    private const uint DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const uint DBT_DEVTYP_VOLUME = 0x00000002;
    private const uint DBT_DEVTYP_DEVICEINTERFACE = 0x00000005;
    private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;
    private const int RemovableDriveProbeTimeoutMs = 1200;
    private const ushort DBTF_MEDIA = 0x0001;
    private const ushort DBTF_NET = 0x0002;

    private static readonly Guid GuidDevInterfaceVolume = new("53F5630D-B6BF-11D0-94F2-00A0C91EFB8B");

    private const uint ERROR_SUCCESS = 0;
    private const uint ERROR_MORE_DATA = 234;
    private const uint ERROR_CONNECTION_UNAVAIL = 1201;

    private static readonly ConcurrentDictionary<char, Task<DriveModel>> InFlightNetworkProbes = new();

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_HDR
    {
        public uint dbch_size;
        public uint dbch_devicetype;
        public uint dbch_reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_VOLUME
    {
        public uint dbcv_size;
        public uint dbcv_devicetype;
        public uint dbcv_reserved;
        public uint dbcv_unitmask;
        public ushort dbcv_flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_DEVICEINTERFACE_HEADER
    {
        public uint dbcc_size;
        public uint dbcc_devicetype;
        public uint dbcc_reserved;
        public Guid dbcc_classguid;
        public char dbcc_name;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterDeviceNotificationW", SetLastError = true)]
    private static unsafe partial nint RegisterDeviceNotificationW(
        nint hRecipient,
        DEV_BROADCAST_DEVICEINTERFACE_HEADER* notificationFilter,
        uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterDeviceNotification(nint handle);

    /// <summary>
    /// Registers a window to receive volume device arrival/removal notifications via `WM_DEVICECHANGE`
    /// (`GUID_DEVINTERFACE_VOLUME`), catching USB sticks, external SSDs, card readers, and virtual mounts.
    /// </summary>
    public static unsafe nint RegisterVolumeNotifications(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero)
            return nint.Zero;
        try
        {
            DEV_BROADCAST_DEVICEINTERFACE_HEADER filter = new()
            {
                dbcc_size = (uint)sizeof(DEV_BROADCAST_DEVICEINTERFACE_HEADER),
                dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE,
                dbcc_reserved = 0,
                dbcc_classguid = GuidDevInterfaceVolume,
                dbcc_name = '\0',
            };
            return RegisterDeviceNotificationW(hwnd, &filter, DEVICE_NOTIFY_WINDOW_HANDLE);
        }
        catch
        {
            return nint.Zero;
        }
    }

    public static void UnregisterVolumeNotifications(nint handle)
    {
        if (!OperatingSystem.IsWindows() || handle == nint.Zero)
            return;
        try { UnregisterDeviceNotification(handle); }
        catch { }
    }

    /// <summary>
    /// Returns a bitmask of Removable and Optical drive letters that are currently ready (have media),
    /// without touching network drives. Used to detect SD-card / USB media insertion/ejection when the
    /// drive letter itself stays assigned in `GetLogicalDrives()`.
    /// </summary>
    public static uint GetReadyRemovableMask()
    {
        if (!OperatingSystem.IsWindows())
            return 0;

        uint present = GetLogicalDrives();
        uint ready = 0;
        for (int i = 0; i < 26; i++)
        {
            if ((present & (1u << i)) == 0) continue;
            string root = $"{(char)('A' + i)}:\\";
            try
            {
                var di = new DriveInfo(root);
                if (di.DriveType is DriveType.Removable or DriveType.CDRom && di.IsReady)
                    ready |= 1u << i;
            }
            catch
            {
                // Ignore transient unplug errors
            }
        }
        return ready;
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetLogicalDrives();

    /// <summary>Returns the current Windows logical drive bitmask (bit 0 = A:, bit 25 = Z:).</summary>
    public static uint GetLogicalDriveMask() => OperatingSystem.IsWindows() ? GetLogicalDrives() : 0;

    /// <summary>Expands a Win32 logical drive bitmask into uppercase drive letters.</summary>
    public static IReadOnlyList<char> ParseDriveMask(uint mask)
    {
        if (mask == 0) return [];
        var letters = new List<char>(4);
        for (int i = 0; i < 26; i++)
        {
            if ((mask & (1u << i)) != 0)
                letters.Add((char)('A' + i));
        }
        return letters;
    }

    /// <summary>Computes added and removed drive letters between two logical drive bitmasks.</summary>
    public static (IReadOnlyList<char> Added, IReadOnlyList<char> Removed) DiffDriveMasks(uint previousMask, uint currentMask)
        => (ParseDriveMask(currentMask & ~previousMask), ParseDriveMask(previousMask & ~currentMask));

    /// <summary>Parses a Win32 `WM_DEVICECHANGE` window message safely without reflection (NativeAOT-safe).</summary>
    public static unsafe DeviceChangeEvent ParseDeviceChangeMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg != WM_DEVICECHANGE)
            return default;

        DeviceChangeKind kind = (uint)wParam switch
        {
            DBT_DEVNODES_CHANGED => DeviceChangeKind.NodesChanged,
            DBT_DEVICEARRIVAL => DeviceChangeKind.Arrival,
            DBT_DEVICEQUERYREMOVE => DeviceChangeKind.QueryRemove,
            DBT_DEVICEREMOVECOMPLETE => DeviceChangeKind.RemoveComplete,
            _ => DeviceChangeKind.None,
        };
        if (kind == DeviceChangeKind.None)
            return default;

        uint volumeMask = 0;
        bool isMedia = false;
        bool isNet = false;

        if (lParam != nint.Zero && kind != DeviceChangeKind.NodesChanged)
        {
            var hdr = (DEV_BROADCAST_HDR*)lParam;
            if (hdr->dbch_devicetype == DBT_DEVTYP_VOLUME && hdr->dbch_size >= (uint)sizeof(DEV_BROADCAST_VOLUME))
            {
                var vol = (DEV_BROADCAST_VOLUME*)lParam;
                volumeMask = vol->dbcv_unitmask;
                isMedia = (vol->dbcv_flags & DBTF_MEDIA) != 0;
                isNet = (vol->dbcv_flags & DBTF_NET) != 0;
            }
        }

        return new DeviceChangeEvent(kind, volumeMask, isMedia, isNet);
    }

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

    /// <summary>
    /// Extracts the SMB server host from a UNC path, or returns `null` for non-SMB/virtual redirectors
    /// (WebDAV, WSL, VirtualBox, RDP `tsclient`, VMware, localhost).
    /// </summary>
    public static string? TryExtractSmbServer(string? uncPath)
    {
        if (string.IsNullOrWhiteSpace(uncPath)) return null;
        string norm = uncPath.Replace('/', '\\');
        if (!norm.StartsWith(@"\\", StringComparison.Ordinal) || norm.StartsWith(@"\\?\", StringComparison.Ordinal))
            return null;

        string rest = norm[2..];
        int sep = rest.IndexOf('\\');
        string host = (sep >= 0 ? rest[..sep] : rest).Trim();
        if (string.IsNullOrEmpty(host) || host.Contains('@'))
            return null;

        if (host.Equals("wsl.localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("wsl$", StringComparison.OrdinalIgnoreCase)
            || host.Equals("vboxsvr", StringComparison.OrdinalIgnoreCase)
            || host.Equals("tsclient", StringComparison.OrdinalIgnoreCase)
            || host.Equals("vmware-host", StringComparison.OrdinalIgnoreCase)
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.Ordinal))
        {
            return null;
        }

        return host;
    }

    /// <summary>
    /// Queries `WNetGetConnectionW` for a mapped drive letter, including remembered/disconnected drives
    /// (`ERROR_CONNECTION_UNAVAIL = 1201`).
    /// </summary>
    public static bool TryGetMappedNetworkShare(char letter, out string? uncPath, out bool isDisconnected)
    {
        uncPath = null;
        isDisconnected = false;
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            string local = $"{char.ToUpperInvariant(letter)}:";
            int len = 512;
            char[] buf = new char[len];
            uint rc = WNetGetConnectionW(local, buf, ref len);
            if (rc == ERROR_MORE_DATA && len > buf.Length && len <= 4096)
            {
                buf = new char[len];
                rc = WNetGetConnectionW(local, buf, ref len);
            }

            if (rc is ERROR_SUCCESS or ERROR_CONNECTION_UNAVAIL)
            {
                int nullIdx = Array.IndexOf(buf, '\0');
                string raw = (nullIdx >= 0 ? new string(buf, 0, nullIdx) : new string(buf)).Trim();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    uncPath = raw;
                    isDisconnected = rc == ERROR_CONNECTION_UNAVAIL;
                    return true;
                }
            }
        }
        catch
        {
            // Ignore when disconnected or unsupported
        }
        return false;
    }

    private static string? TryGetMappedNetworkShare(char letter)
        => TryGetMappedNetworkShare(letter, out string? unc, out _) ? unc : null;

    private static async Task<bool> ProbeTcp445Async(string host, int timeoutMs, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeoutMs);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, 445, linked.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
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

    public static DiskKind DetectDiskKind(string path, IReadOnlyDictionary<string, string>? overrides = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return DiskKind.Unknown;

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            return DiskKind.Network;

        string? root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || !char.IsAsciiLetter(root[0]))
            return DiskKind.Unknown;

        char letter = char.ToUpperInvariant(root[0]);
        if (overrides is not null &&
            (overrides.TryGetValue($"{letter}:", out var rawOverride) || overrides.TryGetValue($"{letter}", out rawOverride)) &&
            Enum.TryParse<DiskKind>(rawOverride, ignoreCase: true, out var parsedKind))
        {
            return parsedKind;
        }

        try
        {
            var di = new DriveInfo(root);
            if (di.DriveType == DriveType.Network) return DiskKind.Network;
            if (di.DriveType == DriveType.Removable) return DiskKind.UsbStick;
            if (OperatingSystem.IsWindows() && TryDetectIsHdd(letter) == true) return DiskKind.Hdd;
            return DiskKind.NvmeSsd;
        }
        catch
        {
            return DiskKind.Unknown;
        }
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

        if (kind == DriveKind.Network)
        {
            TryGetMappedNetworkShare(letter, out string? unc, out bool isDisconnected);
            string networkLabel = !string.IsNullOrWhiteSpace(unc) ? FormatNetworkShareLabel(unc) : "Network Drive";

            if (isDisconnected)
            {
                string? smbHost = TryExtractSmbServer(unc);
                if (smbHost is null)
                    return new DriveModel(letter, d.Name, networkLabel, "", 0, 0, kind, IsOffline: true);

                bool reachable = await ProbeTcp445Async(smbHost, NetworkSmbTcpProbeTimeoutMs, ct).ConfigureAwait(false);
                if (!reachable)
                    return new DriveModel(letter, d.Name, networkLabel, "", 0, 0, kind, IsOffline: true);
            }

            Task<DriveModel> netProbe = InFlightNetworkProbes.GetOrAdd(letter, key => Task.Run(() =>
            {
                try
                {
                    if (!d.IsReady)
                        return new DriveModel(letter, d.Name, networkLabel, "", 0, 0, kind, IsOffline: true);

                    string label = !string.IsNullOrWhiteSpace(unc) ? networkLabel : (d.VolumeLabel ?? networkLabel);
                    string fs = d.DriveFormat ?? "";
                    ulong total = (ulong)Math.Max(0, d.TotalSize);
                    ulong free = (ulong)Math.Max(0, d.AvailableFreeSpace);
                    return new DriveModel(letter, d.Name, label, fs, total, free, kind, IsOffline: false);
                }
                catch
                {
                    return new DriveModel(letter, d.Name, networkLabel, "", 0, 0, kind, IsOffline: true);
                }
                finally
                {
                    InFlightNetworkProbes.TryRemove(key, out _);
                }
            }));

            var completed = await Task.WhenAny(netProbe, Task.Delay(NetworkDriveProbeTimeoutMs, ct)).ConfigureAwait(false);
            if (completed != netProbe)
                return new DriveModel(letter, d.Name, networkLabel, "", 0, 0, kind, IsOffline: true);

            return await netProbe.ConfigureAwait(false);
        }

        string? nonNetLabel = null;
        var probeTask = Task.Run(() =>
        {
            try
            {
                if (!d.IsReady)
                    return new DriveModel(letter, d.Name, nonNetLabel ?? "", "", 0, 0, kind, NoMedia: true);

                string label = !string.IsNullOrWhiteSpace(nonNetLabel) ? nonNetLabel : (d.VolumeLabel ?? "");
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
                return new DriveModel(letter, d.Name, nonNetLabel ?? "", "", 0, 0, kind, NoMedia: true);
            }
        }, ct);

        if (kind is DriveKind.Removable or DriveKind.Optical)
        {
            var completed = await Task.WhenAny(probeTask, Task.Delay(RemovableDriveProbeTimeoutMs, ct)).ConfigureAwait(false);
            if (completed != probeTask)
                return new DriveModel(letter, d.Name, "", "", 0, 0, kind, NoMedia: true);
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

    public bool EditFile(string path, out string? error)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                Verb = "edit",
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
                    FileName = "notepad.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = false,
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
