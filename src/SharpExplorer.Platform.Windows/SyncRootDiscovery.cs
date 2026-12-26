using System.Runtime.InteropServices;
using System.Xml;

namespace SharpExplorer.Platform.Windows;

public readonly record struct SidebarPlaceItem(string Name, string Path, string Provider, bool IsShellOnly = false);

public sealed record DiscoveredPlaces(
    IReadOnlyList<SidebarPlaceItem> CloudRoots,
    IReadOnlyList<SidebarPlaceItem> WslDistros,
    IReadOnlyList<SidebarPlaceItem> Libraries,
    IReadOnlyList<SidebarPlaceItem> MtpDevices);

/// <summary>
/// NativeAOT-safe discovery of Windows Cloud Sync Roots (OneDrive, Dropbox, Google Drive,
/// iCloud, Proton, Nextcloud, MEGA), WSL distributions, `.library-ms` Libraries, and MTP
/// portable devices. Reads registry strings & XML only — never hydrates cloud placeholders.
/// </summary>
public static partial class SyncRootDiscovery
{
    private static readonly nint HKEY_CURRENT_USER = unchecked((nint)0x80000001);
    private const uint KEY_READ = 0x20019;
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint SPDRP_DEVICEDESC = 0x00000000;
    private const uint SPDRP_FRIENDLYNAME = 0x0000000C;
    private const int ERROR_SUCCESS = 0;
    private const int ERROR_NO_MORE_ITEMS = 259;

    private static readonly Guid GuidDevInterfaceWpd = new("6AC27878-A6FA-4155-BA85-F98F491D4F33");
    private static readonly nint InvalidHandle = new(-1);

    private static readonly Dictionary<string, Environment.SpecialFolder> KnownFolderMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["{FDD39AD0-238F-46AF-ADB4-6C85480369C7}"] = Environment.SpecialFolder.MyDocuments,
        ["{33E28130-4E1E-4676-835A-98395C3BC3BB}"] = Environment.SpecialFolder.MyPictures,
        ["{4BD8D571-6D19-48D3-BE97-422220080E43}"] = Environment.SpecialFolder.MyMusic,
        ["{18989B1D-99B5-455B-841C-AB7C74E4DDFC}"] = Environment.SpecialFolder.MyVideos,
        ["{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}"] = Environment.SpecialFolder.DesktopDirectory,
    };

    public static Task<DiscoveredPlaces> DiscoverAllAsync(CancellationToken ct = default)
        => Task.Run(() => new DiscoveredPlaces(
            DiscoverCloudRoots(),
            DiscoverWslDistros(),
            DiscoverLibraries(),
            DiscoverMtpDevices()), ct);

    public static List<SidebarPlaceItem> DiscoverCloudRoots()
    {
        var results = new List<SidebarPlaceItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddIfValid(string name, string? path, string provider)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string norm = path.Trim().Replace('/', '\\').TrimEnd('\\');
            if (norm.Length == 0 || !seen.Add(norm)) return;
            try
            {
                if (!Directory.Exists(norm)) return;
                results.Add(new SidebarPlaceItem(name, norm, provider));
            }
            catch { }
        }

        if (OperatingSystem.IsWindows())
        {
            // Registry: HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager\* \UserSyncRoots
            foreach (string subKey in EnumSubKeyNames(HKEY_CURRENT_USER, @"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager"))
            {
                string rootsPath = $@"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager\{subKey}\UserSyncRoots";
                foreach (var (_, val) in EnumStringValues(HKEY_CURRENT_USER, rootsPath))
                {
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    string provider = DetectCloudProvider(subKey, val);
                    string display = Path.GetFileName(val.TrimEnd('\\', '/'));
                    if (string.IsNullOrWhiteSpace(display)) display = provider;
                    AddIfValid(display, val, provider);
                }
            }
        }

        // Well-known env/profile paths (deduped against SyncRootManager)
        AddIfValid("OneDrive", Environment.GetEnvironmentVariable("OneDrive"), "OneDrive");
        AddIfValid("OneDrive (Work)", Environment.GetEnvironmentVariable("OneDriveCommercial"), "OneDrive");

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            AddIfValid("Dropbox", Path.Combine(profile, "Dropbox"), "Dropbox");
            AddIfValid("Google Drive", Path.Combine(profile, "Google Drive"), "Google Drive");
            AddIfValid("iCloud Drive", Path.Combine(profile, "iCloudDrive"), "iCloud");
            AddIfValid("Proton Drive", Path.Combine(profile, "Proton Drive"), "Proton Drive");
            AddIfValid("Nextcloud", Path.Combine(profile, "Nextcloud"), "Nextcloud");
            AddIfValid("MEGA", Path.Combine(profile, "MEGA"), "MEGA");
        }

        return results;
    }

    public static List<SidebarPlaceItem> DiscoverWslDistros()
    {
        var results = new List<SidebarPlaceItem>();
        if (!OperatingSystem.IsWindows()) return results;

        foreach (string subKey in EnumSubKeyNames(HKEY_CURRENT_USER, @"Software\Microsoft\Windows\CurrentVersion\Lxss"))
        {
            string fullSub = $@"Software\Microsoft\Windows\CurrentVersion\Lxss\{subKey}";
            string? distro = ReadStringValue(HKEY_CURRENT_USER, fullSub, "DistributionName");
            if (string.IsNullOrWhiteSpace(distro)) continue;
            string unc = $@"\\wsl.localhost\{distro}";
            results.Add(new SidebarPlaceItem(distro, unc, "WSL"));
        }
        results.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    public static List<SidebarPlaceItem> DiscoverLibraries()
    {
        var results = new List<SidebarPlaceItem>();
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData)) return results;
            string libDir = Path.Combine(appData, "Microsoft", "Windows", "Libraries");
            if (!Directory.Exists(libDir)) return results;

            foreach (string file in Directory.EnumerateFiles(libDir, "*.library-ms"))
            {
                try
                {
                    string xml = File.ReadAllText(file);
                    string name = Path.GetFileNameWithoutExtension(file);
                    string? target = ParseLibraryMsXml(xml);
                    if (!string.IsNullOrWhiteSpace(target))
                        results.Add(new SidebarPlaceItem(name, target, "Library"));
                }
                catch { }
            }
        }
        catch { }

        results.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    /// <summary>
    /// Extracts the default folder path from a Windows `.library-ms` XML file, resolving
    /// `knownfolder:{GUID}` tokens without touching the shell.
    /// </summary>
    public static string? ParseLibraryMsXml(string xml, Func<string, string?>? knownFolderResolver = null)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        try
        {
            var doc = new XmlDocument { XmlResolver = null };
            using var sr = new StringReader(xml);
            using var xr = XmlReader.Create(sr, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            doc.Load(xr);

            var nodes = doc.GetElementsByTagName("url");
            string? fallback = null;
            for (int i = 0; i < nodes.Count; i++)
            {
                string? rawUrl = nodes[i]?.InnerText?.Trim();
                if (string.IsNullOrEmpty(rawUrl)) continue;

                string? resolved = rawUrl;
                if (rawUrl.StartsWith("knownfolder:", StringComparison.OrdinalIgnoreCase))
                {
                    string guid = rawUrl["knownfolder:".Length..].Trim();
                    resolved = knownFolderResolver is not null
                        ? knownFolderResolver(guid)
                        : ResolveKnownFolder(guid);
                }

                if (string.IsNullOrWhiteSpace(resolved)) continue;
                if (fallback is null) fallback = resolved;
                if (knownFolderResolver is not null || Directory.Exists(resolved))
                    return resolved;
            }
            return fallback;
        }
        catch
        {
            return null;
        }
    }

    public static unsafe List<SidebarPlaceItem> DiscoverMtpDevices()
    {
        var results = new List<SidebarPlaceItem>();
        if (!OperatingSystem.IsWindows()) return results;

        Guid wpdGuid = GuidDevInterfaceWpd;
        nint devInfoSet = SetupDiGetClassDevsW(&wpdGuid, null, nint.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfoSet == InvalidHandle || devInfoSet == nint.Zero)
            return results;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            for (uint index = 0; index < 32; index++)
            {
                SP_DEVINFO_DATA devData = new() { cbSize = (uint)sizeof(SP_DEVINFO_DATA) };
                if (!SetupDiEnumDeviceInfo(devInfoSet, index, &devData))
                    break;

                string? name = ReadDeviceProperty(devInfoSet, &devData, SPDRP_FRIENDLYNAME)
                    ?? ReadDeviceProperty(devInfoSet, &devData, SPDRP_DEVICEDESC);
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                    continue;

                results.Add(new SidebarPlaceItem(name, "shell:MyComputerFolder", "MTP", IsShellOnly: true));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }
        return results;
    }

    private static string? ResolveKnownFolder(string guid)
    {
        if (KnownFolderMap.TryGetValue(guid, out var sf))
        {
            string p = Environment.GetFolderPath(sf);
            return string.IsNullOrEmpty(p) ? null : p;
        }
        return null;
    }

    private static string DetectCloudProvider(string subKey, string path)
    {
        string combined = (subKey + " " + path).ToLowerInvariant();
        if (combined.Contains("onedrive")) return "OneDrive";
        if (combined.Contains("dropbox")) return "Dropbox";
        if (combined.Contains("google")) return "Google Drive";
        if (combined.Contains("icloud")) return "iCloud";
        if (combined.Contains("proton")) return "Proton Drive";
        if (combined.Contains("nextcloud")) return "Nextcloud";
        if (combined.Contains("mega")) return "MEGA";
        return "Cloud";
    }

    private static unsafe List<string> EnumSubKeyNames(nint root, string subKeyPath)
    {
        var list = new List<string>();
        if (RegOpenKeyExW(root, subKeyPath, 0, KEY_READ, out nint hKey) != ERROR_SUCCESS)
            return list;
        try
        {
            char* buf = stackalloc char[256];
            for (uint i = 0; i < 128; i++)
            {
                uint len = 256;
                int rc = RegEnumKeyExW(hKey, i, buf, ref len, nint.Zero, null, nint.Zero, nint.Zero);
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc == ERROR_SUCCESS && len > 0)
                    list.Add(new string(buf, 0, (int)len));
            }
        }
        finally
        {
            RegCloseKey(hKey);
        }
        return list;
    }

    private static unsafe List<(string Name, string Value)> EnumStringValues(nint root, string subKeyPath)
    {
        var list = new List<(string, string)>();
        if (RegOpenKeyExW(root, subKeyPath, 0, KEY_READ, out nint hKey) != ERROR_SUCCESS)
            return list;
        try
        {
            char* nameBuf = stackalloc char[256];
            byte* dataBuf = stackalloc byte[2048];
            for (uint i = 0; i < 64; i++)
            {
                uint nameLen = 256;
                uint type = 0;
                uint dataLen = 2048;
                int rc = RegEnumValueW(hKey, i, nameBuf, ref nameLen, nint.Zero, out type, dataBuf, ref dataLen);
                if (rc == ERROR_NO_MORE_ITEMS) break;
                if (rc == ERROR_SUCCESS && type is 1 or 2 /* REG_SZ / REG_EXPAND_SZ */ && dataLen >= 2)
                {
                    string n = new(nameBuf, 0, (int)nameLen);
                    string v = new string((char*)dataBuf, 0, (int)(dataLen / 2)).TrimEnd('\0');
                    if (type == 2) v = Environment.ExpandEnvironmentVariables(v);
                    list.Add((n, v));
                }
            }
        }
        finally
        {
            RegCloseKey(hKey);
        }
        return list;
    }

    private static unsafe string? ReadStringValue(nint root, string subKeyPath, string valueName)
    {
        if (RegOpenKeyExW(root, subKeyPath, 0, KEY_READ, out nint hKey) != ERROR_SUCCESS)
            return null;
        try
        {
            byte* dataBuf = stackalloc byte[1024];
            uint dataLen = 1024;
            int rc = RegQueryValueExW(hKey, valueName, nint.Zero, out uint type, dataBuf, ref dataLen);
            if (rc == ERROR_SUCCESS && type is 1 or 2 && dataLen >= 2)
            {
                string v = new string((char*)dataBuf, 0, (int)(dataLen / 2)).TrimEnd('\0');
                return type == 2 ? Environment.ExpandEnvironmentVariables(v) : v;
            }
        }
        finally
        {
            RegCloseKey(hKey);
        }
        return null;
    }

    private static unsafe string? ReadDeviceProperty(nint devInfoSet, SP_DEVINFO_DATA* devData, uint prop)
    {
        byte* buf = stackalloc byte[512];
        if (!SetupDiGetDeviceRegistryPropertyW(devInfoSet, devData, prop, null, buf, 512, null))
            return null;
        string s = new string((char*)buf).TrimEnd('\0');
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "RegOpenKeyExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegOpenKeyExW(nint hKey, string lpSubKey, uint ulOptions, uint samDesired, out nint phkResult);

    [LibraryImport("advapi32.dll")]
    private static partial int RegCloseKey(nint hKey);

    [LibraryImport("advapi32.dll", EntryPoint = "RegEnumKeyExW")]
    private static unsafe partial int RegEnumKeyExW(nint hKey, uint dwIndex, char* lpName, ref uint lpcchName, nint lpReserved, char* lpClass, nint lpcchClass, nint lpftLastWriteTime);

    [LibraryImport("advapi32.dll", EntryPoint = "RegEnumValueW")]
    private static unsafe partial int RegEnumValueW(nint hKey, uint dwIndex, char* lpValueName, ref uint lpcchValueName, nint lpReserved, out uint lpType, byte* lpData, ref uint lpcbData);

    [LibraryImport("advapi32.dll", EntryPoint = "RegQueryValueExW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int RegQueryValueExW(nint hKey, string lpValueName, nint lpReserved, out uint lpType, byte* lpData, ref uint lpcbData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static unsafe partial nint SetupDiGetClassDevsW(Guid* classGuid, string? enumerator, nint hwndParent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiEnumDeviceInfo(nint deviceInfoSet, uint memberIndex, SP_DEVINFO_DATA* deviceInfoData);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetupDiGetDeviceRegistryPropertyW(nint deviceInfoSet, SP_DEVINFO_DATA* deviceInfoData, uint property, uint* propertyRegDataType, byte* propertyBuffer, uint propertyBufferSize, uint* requiredSize);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);
}
