using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using ScreenSaverSettings.Native;

namespace ScreenSaverSettings.Services;

public enum SlideshowSpeed
{
    Slow = 0,
    Medium = 1,
    Fast = 2,
}

/// <summary>
/// Options for the built-in "Photos" screen saver (PhotoScreensaver.scr).
/// The folder is stored as a base64-encoded shell ID list in "EncryptedPIDL" (it isn't actually encrypted).
/// </summary>
public sealed class PhotosOptions
{
    private const string KeyPath = @"Software\Microsoft\Windows Photo Viewer\Slideshow\Screensaver";

    private string? _storedPidl;
    private bool _folderChanged;

    public SlideshowSpeed Speed { get; set; } = SlideshowSpeed.Medium;

    public bool Shuffle { get; set; }

    /// <summary>File system path of the chosen folder, if it has one.</summary>
    public string? FolderPath { get; private set; }

    /// <summary>Friendly name of the chosen folder.</summary>
    public string FolderDisplayName { get; private set; } = "Pictures";

    /// <summary>True when no folder was ever chosen and the screen saver uses your Pictures.</summary>
    public bool IsDefaultFolder => _storedPidl is null && !_folderChanged;

    /// <summary>Folder to look in when counting pictures.</summary>
    public string? EffectiveFolderPath =>
        FolderPath ?? (IsDefaultFolder ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : null);

    public static PhotosOptions Load()
    {
        var o = new PhotosOptions();
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key is null)
        {
            return o;
        }

        if (key.GetValue("Speed") is int speed && speed is >= 0 and <= 2)
        {
            o.Speed = (SlideshowSpeed)speed;
        }

        o.Shuffle = key.GetValue("Shuffle") is int shuffle && shuffle != 0;

        if (key.GetValue("EncryptedPIDL") is string encoded && !string.IsNullOrWhiteSpace(encoded))
        {
            o._storedPidl = encoded;
            if (TryDescribe(encoded, out var path, out var name))
            {
                o.FolderPath = path;
                o.FolderDisplayName = name;
            }
            else
            {
                o.FolderDisplayName = "A folder that can't be found";
            }
        }

        return o;
    }

    public void SetFolder(string path)
    {
        FolderPath = path;
        FolderDisplayName = Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;
        _folderChanged = true;
    }

    public void Save()
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("Speed", (int)Speed, RegistryValueKind.DWord);
        key.SetValue("Shuffle", Shuffle ? 1 : 0, RegistryValueKind.DWord);

        if (_folderChanged && FolderPath is not null)
        {
            key.SetValue("EncryptedPIDL", EncodeFolder(FolderPath), RegistryValueKind.String);
            _storedPidl = key.GetValue("EncryptedPIDL") as string;
            _folderChanged = false;
        }
    }

    private static string EncodeFolder(string path)
    {
        var hr = NativeMethods.SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _);
        if (hr != 0 || pidl == IntPtr.Zero)
        {
            throw new IOException($"Windows couldn't find the folder \"{path}\".");
        }

        try
        {
            var bytes = new byte[NativeMethods.ILGetSize(pidl)];
            Marshal.Copy(pidl, bytes, 0, bytes.Length);
            return Convert.ToBase64String(bytes);
        }
        finally
        {
            NativeMethods.CoTaskMemFree(pidl);
        }
    }

    private static bool TryDescribe(string encoded, out string? path, out string name)
    {
        path = null;
        name = string.Empty;

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(encoded.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        if (!IsWellFormedIdList(bytes))
        {
            return false;
        }

        var pidl = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pidl, bytes.Length);

            var sb = new StringBuilder(1024);
            if (NativeMethods.SHGetPathFromIDListEx(pidl, sb, sb.Capacity, 0) && sb.Length > 0)
            {
                path = sb.ToString();
            }

            if (NativeMethods.SHGetNameFromIDList(pidl, NativeMethods.SIGDN_NORMALDISPLAY, out var namePtr) == 0)
            {
                name = Marshal.PtrToStringUni(namePtr) ?? string.Empty;
                NativeMethods.CoTaskMemFree(namePtr);
            }

            if (name.Length == 0)
            {
                name = path ?? "Pictures";
            }

            return true;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    /// <summary>Walks the ID list so we never hand Windows a malformed one.</summary>
    private static bool IsWellFormedIdList(byte[] bytes)
    {
        var offset = 0;
        while (offset + 2 <= bytes.Length)
        {
            int cb = BitConverter.ToUInt16(bytes, offset);
            if (cb == 0)
            {
                return true;
            }

            if (cb < 2 || offset + cb > bytes.Length)
            {
                return false;
            }

            offset += cb;
        }

        return false;
    }
}
