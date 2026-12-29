using System.Runtime.InteropServices;
using System.Text;

namespace SharpExplorer.Platform.Windows;

/// <summary>
/// NativeAOT-safe updater for Windows shortcut icons (`.lnk` via direct `IShellLinkW` / `IPersistFile`
/// COM vtable calls, and `.url` via `[InternetShortcut]` INI `IconFile` / `IconIndex`).
/// Updates persist directly on the shortcut file so the new icon works everywhere in Windows,
/// including outside SharpExplorer.
/// </summary>
public static partial class ShortcutIconUpdater
{
    private const uint CLSCTX_INPROC_SERVER = 0x1;
    private const uint STGM_READWRITE = 0x00000002;
    private const uint SHCNE_UPDATEITEM = 0x00002000;
    private const uint SHCNF_PATHW = 0x0005;

    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid IidIShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid IidIPersistFile = new("0000010B-0000-0000-C000-000000000046");

    public static bool SetShortcutIcon(string shortcutPath, string icoPath, int iconIndex, out string? error)
    {
        error = null;
        if (!OperatingSystem.IsWindows())
        {
            error = "Shortcut icon editing is only supported on Windows.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(shortcutPath))
        {
            error = "Shortcut file does not exist.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(icoPath) || !File.Exists(icoPath))
        {
            error = "Icon file does not exist.";
            return false;
        }

        string ext = Path.GetExtension(shortcutPath);
        bool ok = ext.Equals(".url", StringComparison.OrdinalIgnoreCase)
            ? SetUrlIcon(shortcutPath, icoPath, iconIndex, out error)
            : ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                ? SetLnkIcon(shortcutPath, icoPath, iconIndex, out error)
                : false;

        if (ok)
        {
            try
            {
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW, shortcutPath, nint.Zero);
            }
            catch
            {
                // Best-effort shell notification
            }
        }
        else if (error is null)
        {
            error = "Unsupported shortcut type.";
        }

        return ok;
    }

    private static bool SetUrlIcon(string urlPath, string icoPath, int iconIndex, out string? error)
    {
        error = null;
        try
        {
            var lines = File.ReadAllLines(urlPath).ToList();
            int sectionStart = -1;
            int sectionEnd = lines.Count;
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase))
                {
                    sectionStart = i;
                    for (int j = i + 1; j < lines.Count; j++)
                    {
                        string next = lines[j].Trim();
                        if (next.StartsWith('[') && next.EndsWith(']'))
                        {
                            sectionEnd = j;
                            break;
                        }
                    }
                    break;
                }
            }

            if (sectionStart < 0)
            {
                lines.Add("[InternetShortcut]");
                lines.Add($"IconFile={icoPath}");
                lines.Add($"IconIndex={iconIndex}");
            }
            else
            {
                bool replacedFile = false;
                bool replacedIdx = false;
                for (int i = sectionStart + 1; i < sectionEnd; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = $"IconFile={icoPath}";
                        replacedFile = true;
                    }
                    else if (trimmed.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = $"IconIndex={iconIndex}";
                        replacedIdx = true;
                    }
                }
                if (!replacedFile)
                {
                    lines.Insert(sectionEnd, $"IconFile={icoPath}");
                    sectionEnd++;
                }
                if (!replacedIdx)
                {
                    lines.Insert(sectionEnd, $"IconIndex={iconIndex}");
                }
            }

            File.WriteAllLines(urlPath, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static unsafe bool SetLnkIcon(string lnkPath, string icoPath, int iconIndex, out string? error)
    {
        error = null;
        nint shellLink = nint.Zero;
        nint persistFile = nint.Zero;

        try
        {
            Guid clsid = ClsidShellLink;
            Guid iidLink = IidIShellLinkW;
            int hr = CoCreateInstance(&clsid, nint.Zero, CLSCTX_INPROC_SERVER, &iidLink, &shellLink);
            if (hr < 0 || shellLink == nint.Zero)
            {
                error = $"Failed to create ShellLink (0x{hr:X8}).";
                return false;
            }

            // IUnknown::QueryInterface is vtable slot 0
            Guid iidPersist = IidIPersistFile;
            nint* linkVtbl = *(nint**)shellLink;
            var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)linkVtbl[0];
            hr = qi(shellLink, &iidPersist, &persistFile);
            if (hr < 0 || persistFile == nint.Zero)
            {
                error = $"Failed to query IPersistFile (0x{hr:X8}).";
                return false;
            }

            // IPersistFile::Load is vtable slot 5
            nint* pfVtbl = *(nint**)persistFile;
            var load = (delegate* unmanaged[Stdcall]<nint, char*, uint, int>)pfVtbl[5];
            fixed (char* pLnk = lnkPath)
                hr = load(persistFile, pLnk, STGM_READWRITE);
            if (hr < 0)
            {
                error = $"Failed to open shortcut (0x{hr:X8}).";
                return false;
            }

            // IShellLinkW::SetIconLocation is vtable slot 17
            var setIcon = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)linkVtbl[17];
            fixed (char* pIco = icoPath)
                hr = setIcon(shellLink, pIco, iconIndex);
            if (hr < 0)
            {
                error = $"Failed to set icon location (0x{hr:X8}).";
                return false;
            }

            // IPersistFile::Save is vtable slot 6
            var save = (delegate* unmanaged[Stdcall]<nint, char*, int, int>)pfVtbl[6];
            fixed (char* pLnk = lnkPath)
                hr = save(persistFile, pLnk, 1);
            if (hr < 0)
            {
                error = $"Failed to save shortcut (0x{hr:X8}).";
                return false;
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
            if (persistFile != nint.Zero)
            {
                nint* vtbl = *(nint**)persistFile;
                var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
                release(persistFile);
            }
            if (shellLink != nint.Zero)
            {
                nint* vtbl = *(nint**)shellLink;
                var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
                release(shellLink);
            }
        }
    }

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint dwClsContext, Guid* riid, nint* ppv);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial void SHChangeNotify(uint wEventId, uint uFlags, string dwItem1, nint dwItem2);
}
