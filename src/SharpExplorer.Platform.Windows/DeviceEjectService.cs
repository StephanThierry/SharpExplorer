using System.Runtime.InteropServices;
using SharpExplorer.Core.Model;

namespace SharpExplorer.Platform.Windows;

public readonly record struct DeviceEjectResult(
    bool Succeeded,
    string Message,
    uint ParentDevInst = 0,
    int VetoType = 0,
    string? VetoName = null);

/// <summary>
/// NativeAOT-safe safe USB/removable drive eject and reconnect service backed by
/// `setupapi.dll` + `cfgmgr32.dll` (`CM_Request_Device_EjectW` / `CM_Reenumerate_DevNode`).
/// </summary>
public static partial class DeviceEjectService
{
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x002D1080;
    private const uint IOCTL_STORAGE_EJECT_MEDIA = 0x002D4808;
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint CR_SUCCESS = 0;
    private const uint CM_REENUMERATE_SYNCHRONOUS = 0x00000001;
    private const uint CM_REENUMERATE_RETRY_INSTALLATION = 0x00000002;
    private const int ERROR_SUCCESS = 0;

    private static readonly Guid GuidDevInterfaceDisk = new("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");
    private static readonly nint InvalidHandle = new(-1);

    public static bool CanEjectDrive(DriveModel drive)
    {
        if (drive.Kind is not (DriveKind.Removable or DriveKind.External or DriveKind.Optical))
            return false;

        try
        {
            string sys = Environment.SystemDirectory;
            if (!string.IsNullOrEmpty(sys) && sys.Length >= 2 && sys[1] == ':'
                && char.ToUpperInvariant(sys[0]) == char.ToUpperInvariant(drive.Letter))
            {
                return false;
            }
        }
        catch { }

        return true;
    }

    public static string FormatVetoMessage(int vetoType, string? vetoName)
    {
        string target = string.IsNullOrWhiteSpace(vetoName) ? "" : $" ({vetoName})";
        return vetoType switch
        {
            1 => $"Eject blocked by an unknown legacy driver{target}.",
            2 => $"Eject cancelled by an open program or handle{target}. Close any files on the drive and try again.",
            3 => $"Eject failed{target}.",
            4 => $"A restart is required before removing this device{target}.",
            5 => $"This device is non-removable{target}.",
            6 => $"Eject blocked by an open handle or process{target}. Close programs using the drive.",
            7 => $"Eject vetoed by a Windows service{target}.",
            8 => $"Device is already marked for removal{target}.",
            9 => $"An attached device prevented ejection{target}.",
            10 => $"Driver refused to unload{target}.",
            11 => $"Insufficient rights to eject this device{target}.",
            12 => $"Device is required for system operation{target}.",
            13 => $"Device has illegal resource conflicts{target}.",
            14 => $"Driver refused surprise removal{target}.",
            _ => $"Windows could not safely eject the device{target} (veto code {vetoType}).",
        };
    }

    public static unsafe DeviceEjectResult EjectDrive(char letter)
    {
        if (!OperatingSystem.IsWindows())
            return new DeviceEjectResult(false, "Safe eject is only supported on Windows.");

        char upper = char.ToUpperInvariant(letter);
        uint deviceNumber = 0;
        bool gotNumber = false;
        nint volHandle = CreateFileW($@"\\.\{upper}:", 0, FILE_SHARE_READ | FILE_SHARE_WRITE, nint.Zero, OPEN_EXISTING, 0, nint.Zero);
        if (volHandle != InvalidHandle && volHandle != nint.Zero)
        {
            try
            {
                STORAGE_DEVICE_NUMBER sdn = default;
                if (DeviceIoControl(volHandle, IOCTL_STORAGE_GET_DEVICE_NUMBER, nint.Zero, 0, &sdn, (uint)sizeof(STORAGE_DEVICE_NUMBER), out _, nint.Zero))
                {
                    deviceNumber = sdn.DeviceNumber;
                    gotNumber = true;
                }
            }
            finally
            {
                CloseHandle(volHandle);
            }
        }

        if (gotNumber && TryFindDiskDevInst(deviceNumber, out uint devInst))
        {
            uint targetInst = CM_Get_Parent(out uint parentInst, devInst, 0) == CR_SUCCESS && parentInst != 0
                ? parentInst
                : devInst;

            char* vetoBuf = stackalloc char[512];
            vetoBuf[0] = '\0';
            uint cr = CM_Request_Device_EjectW(targetInst, out uint vetoType, vetoBuf, 512, 0);
            if (cr == CR_SUCCESS && vetoType == 0)
            {
                return new DeviceEjectResult(true, $"Safe to remove drive {upper}:.", ParentDevInst: targetInst);
            }

            string vetoName = ExtractZString(vetoBuf, 512);
            string msg = vetoType != 0
                ? FormatVetoMessage((int)vetoType, vetoName)
                : $"CM_Request_Device_EjectW failed (CR=0x{cr:X}).";
            return new DeviceEjectResult(false, msg, ParentDevInst: targetInst, VetoType: (int)vetoType, VetoName: vetoName);
        }

        // Fallback: IOCTL_STORAGE_EJECT_MEDIA (optical / virtual media)
        nint ejectHandle = CreateFileW($@"\\.\{upper}:", 0x80000000u /* GENERIC_READ */, FILE_SHARE_READ | FILE_SHARE_WRITE, nint.Zero, OPEN_EXISTING, 0, nint.Zero);
        if (ejectHandle != InvalidHandle && ejectHandle != nint.Zero)
        {
            try
            {
                bool ok = DeviceIoControl(ejectHandle, IOCTL_STORAGE_EJECT_MEDIA, nint.Zero, 0, null, 0, out _, nint.Zero);
                return ok
                    ? new DeviceEjectResult(true, $"Ejected media in drive {upper}:.")
                    : new DeviceEjectResult(false, $"Could not eject drive {upper}: (Win32 error {Marshal.GetLastPInvokeError()}).");
            }
            finally
            {
                CloseHandle(ejectHandle);
            }
        }

        return new DeviceEjectResult(false, $"Could not open drive {upper}: for safe ejection.");
    }

    public static bool ReconnectDevice(uint parentDevInst, out string message)
    {
        if (!OperatingSystem.IsWindows())
        {
            message = "Device reconnect is only supported on Windows.";
            return false;
        }

        uint target = parentDevInst;
        if (target == 0)
        {
            uint rc = CM_Locate_DevNodeW(out uint root, null, 0);
            if (rc != CR_SUCCESS)
            {
                message = $"Could not locate root device node (CR=0x{rc:X}).";
                return false;
            }
            target = root;
        }

        uint cr = CM_Reenumerate_DevNode(target, CM_REENUMERATE_SYNCHRONOUS | CM_REENUMERATE_RETRY_INSTALLATION);
        if (cr == CR_SUCCESS)
        {
            message = "Requested Windows to reconnect the device.";
            return true;
        }

        message = $"Could not reconnect device (CR=0x{cr:X}). Unplug and reinsert it physically.";
        return false;
    }

    private static unsafe bool TryFindDiskDevInst(uint targetDeviceNumber, out uint devInst)
    {
        devInst = 0;
        Guid diskGuid = GuidDevInterfaceDisk;
        nint devInfoSet = SetupDiGetClassDevsW(&diskGuid, null, nint.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfoSet == InvalidHandle || devInfoSet == nint.Zero)
            return false;

        try
        {
            byte* detailBuf = stackalloc byte[4096];
            for (uint index = 0; index < 256; index++)
            {
                SP_DEVICE_INTERFACE_DATA ifaceData = new() { cbSize = (uint)sizeof(SP_DEVICE_INTERFACE_DATA) };
                if (!SetupDiEnumDeviceInterfaces(devInfoSet, nint.Zero, &diskGuid, index, &ifaceData))
                    break;

                uint required = 0;
                SetupDiGetDeviceInterfaceDetailW(devInfoSet, &ifaceData, nint.Zero, 0, &required, nint.Zero);
                if (required < 8 || required > 4096)
                    continue;

                *(uint*)detailBuf = 8; // sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W) on x64 (4-byte cbSize + 2-byte char + padding)
                if (nint.Size == 4)
                    *(uint*)detailBuf = 6;

                SP_DEVINFO_DATA devData = new() { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
                if (!SetupDiGetDeviceInterfaceDetailW(devInfoSet, &ifaceData, (nint)detailBuf, required, null, &devData))
                    continue;

                string path = ExtractZString((char*)(detailBuf + 4), ((int)required - 4) / 2);
                if (string.IsNullOrEmpty(path)) continue;

                nint hDisk = CreateFileW(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, nint.Zero, OPEN_EXISTING, 0, nint.Zero);
                if (hDisk == InvalidHandle || hDisk == nint.Zero)
                    continue;

                try
                {
                    STORAGE_DEVICE_NUMBER sdn = default;
                    if (DeviceIoControl(hDisk, IOCTL_STORAGE_GET_DEVICE_NUMBER, nint.Zero, 0, &sdn, (uint)sizeof(STORAGE_DEVICE_NUMBER), out _, nint.Zero)
                        && sdn.DeviceNumber == targetDeviceNumber)
                    {
                        devInst = devData.DevInst;
                        return true;
                    }
                }
                finally
                {
                    CloseHandle(hDisk);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return false;
    }

    private static unsafe string ExtractZString(char* ptr, int maxChars)
    {
        int len = 0;
        while (len < maxChars && ptr[len] != '\0') len++;
        return len == 0 ? "" : new string(ptr, 0, len);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STORAGE_DEVICE_NUMBER
    {
        public uint DeviceType;
        public uint DeviceNumber;
        public uint PartitionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(nint hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, void* lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static unsafe partial nint SetupDiGetClassDevsW(Guid* classGuid, string? enumerator, nint hwndParent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, Guid* interfaceClassGuid, uint memberIndex, SP_DEVICE_INTERFACE_DATA* deviceInterfaceData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiGetDeviceInterfaceDetailW(nint deviceInfoSet, SP_DEVICE_INTERFACE_DATA* deviceInterfaceData, nint deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, uint* requiredSize, nint deviceInfoData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiGetDeviceInterfaceDetailW(nint deviceInfoSet, SP_DEVICE_INTERFACE_DATA* deviceInterfaceData, nint deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, uint* requiredSize, SP_DEVINFO_DATA* deviceInfoData);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Request_Device_EjectW")]
    private static unsafe partial uint CM_Request_Device_EjectW(uint dnDevInst, out uint pVetoType, char* pszVetoName, uint ulNameLength, uint ulFlags);

    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint CM_Locate_DevNodeW(out uint pdnDevInst, string? pDeviceID, uint ulFlags);

    [LibraryImport("cfgmgr32.dll")]
    private static partial uint CM_Reenumerate_DevNode(uint dnDevInst, uint ulFlags);
}
