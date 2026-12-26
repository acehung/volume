using System.Text;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using VolumeControlApp.Models;
using VolumeControlApp.Services;

namespace VolumeControlApp.Platforms.Windows;

public sealed class WindowsSystemEqualizer : ISystemEqualizer
{
    private const string IncludeLine = "Include: VolumeControlApp.eq.txt";
    private const string FilterFileName = "VolumeControlApp.eq.txt";
    private const string Header = "# VolumeControlApp system EQ\r\n";
    private readonly Func<string?> _getConfigDirectory;

    public WindowsSystemEqualizer() : this(FindConfigDirectory) { }

    internal WindowsSystemEqualizer(Func<string?> getConfigDirectory) => _getConfigDirectory = getConfigDirectory;

    public bool IsInstalled
    {
        get
        {
            try
            {
                using var directory = OpenConfigDirectory();
                return directory is not null && directory.Read("config.txt") is not null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false;
            }
        }
    }

    public void Connect()
    {
        using var directory = RequireConfigDirectory();
        var config = directory.Read("config.txt")
            ?? throw new FileNotFoundException("Không tìm thấy config.txt của Equalizer APO.");
        if (HasInclude(config.Text))
            return;

        // Publish a neutral filter before connecting it to the existing configuration.
        directory.Write(FilterFileName, Header, new UTF8Encoding(false));
        directory.Write("config.txt", config.Text + $"\r\n# VolumeControlApp\r\nDevice: all\r\n{IncludeLine}\r\n", config.Encoding);
    }

    public void Apply(string? outputDeviceId, IEnumerable<EqBand> bands, bool bypassed)
    {
        using var directory = RequireConfigDirectory();
        if (directory.Read("config.txt") is not { } config || !HasInclude(config.Text))
            throw new InvalidOperationException("Equalizer APO chưa đọc cấu hình của VolumeControlApp. Hãy kết nối lại EQ hệ thống.");

        directory.Write(FilterFileName, BuildConfiguration(outputDeviceId, bands, bypassed), new UTF8Encoding(false));
    }

    public void Disable()
    {
        using var directory = OpenConfigDirectory();
        if (directory?.Read(FilterFileName) is not null)
            directory.Write(FilterFileName, Header, new UTF8Encoding(false));
    }

    internal static string BuildConfiguration(string? outputDeviceId, IEnumerable<EqBand> bands, bool bypassed)
    {
        var guidStart = outputDeviceId?.LastIndexOf('{') ?? -1;
        if (bypassed || guidStart < 0 || !Guid.TryParseExact(outputDeviceId![guidStart..], "B", out var endpoint))
            return Header;

        var active = bands.Where(band => band.IsEnabled && double.IsFinite(band.Frequency) && double.IsFinite(band.Q)
            && double.IsFinite(band.GainDb) && Enum.IsDefined(band.FilterType)).ToArray();
        if (active.Length == 0)
            return Header;

        var config = new StringBuilder(Header);
        config.Append(CultureInvariant($"Device: {endpoint:B}\r\nStage: post-mix\r\nChannel: all\r\n"));

        var headroom = EqFilterCoefficients.CalculateHeadroom(active.Select(EqFilterCoefficients.Create).ToArray());
        if (headroom > 0)
            config.Append(CultureInvariant($"Preamp: {-headroom:0.00} dB\r\n"));

        foreach (var band in active)
        {
            var type = band.FilterType switch
            {
                EqFilterType.LowShelf => "LSC",
                EqFilterType.HighShelf => "HSC",
                EqFilterType.LowPass => "LPQ",
                EqFilterType.HighPass => "HPQ",
                _ => "PK"
            };
            var frequency = Math.Clamp(band.Frequency, 20, 20000);
            var q = Math.Clamp(band.Q, 0.3, 8);
            var gain = Math.Clamp(band.GainDb, -12, 12);
            config.Append(CultureInvariant($"Filter: ON {type} Fc {frequency:0.##} Hz"));
            if (band.FilterType is not (EqFilterType.LowPass or EqFilterType.HighPass))
                config.Append(CultureInvariant($" Gain {gain:0.##} dB"));
            config.Append(CultureInvariant($" Q {q:0.###}\r\n"));
        }

        return config.ToString();
    }

    private ConfigDirectory? OpenConfigDirectory() => _getConfigDirectory() is { } path ? new ConfigDirectory(path) : null;

    private ConfigDirectory RequireConfigDirectory() => OpenConfigDirectory()
        ?? throw new InvalidOperationException("Hãy cài Equalizer APO và bật nó cho thiết bị đầu ra trong Device Selector.");

    private static string? FindConfigDirectory()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
        var directory = key?.GetValue("ConfigPath") as string;
        if (string.IsNullOrWhiteSpace(directory) && key?.GetValue("InstallPath") is string installPath)
            directory = Path.Combine(installPath, "config");
        return directory;
    }

    private static bool HasInclude(string config)
    {
        using var lines = new StringReader(config);
        while (lines.ReadLine() is { } line)
        {
            var colon = line.IndexOf(':');
            if (colon >= 0 && line[..colon].Trim().Equals("Include", StringComparison.OrdinalIgnoreCase)
                && line[(colon + 1)..].Trim().Equals(FilterFileName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    // Keep every directory component open without delete sharing until publication finishes.
    // All leaf files are opened as reparse points, and temporary files are renamed/deleted
    // by handle so a concurrent pathname substitution cannot redirect a write or cleanup.
    private sealed class ConfigDirectory : IDisposable
    {
        private const uint ReadAttributes = 0x80;
        private const uint DeleteAccess = 0x10000;
        private const uint OpenReparsePoint = 0x00200000;
        private const uint BackupSemantics = 0x02000000;
        private readonly List<SafeFileHandle> _directories = [];
        private readonly string _path;

        public ConfigDirectory(string path)
        {
            // Reject UNC, device namespaces, drive-relative paths and alternate streams.
            if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\'
                || path.AsSpan(2).Contains(':') || path.Contains('/') || path.Contains('\0'))
                throw new IOException("Thư mục Equalizer APO phải là đường dẫn ổ đĩa cục bộ.");

            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var root = Path.GetPathRoot(normalized)!;
            if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                throw new IOException("Thư mục Equalizer APO phải nằm trên ổ đĩa cục bộ.");

            try
            {
                var rootHandle = PinDirectory(root);
                var volumePath = new StringBuilder(1024);
                var length = GetFinalPathNameByHandle(rootHandle, volumePath, (uint)volumePath.Capacity, 1);
                if (length == 0 || length >= volumePath.Capacity)
                    throw FileError(Marshal.GetLastWin32Error());
                var current = volumePath.ToString();
                if (!current.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase)
                    || !current.EndsWith(@"}\", StringComparison.Ordinal))
                    throw new IOException("Thư mục Equalizer APO phải nằm trên ổ đĩa cục bộ trực tiếp.");

                // Use the pinned volume identity rather than a drive letter that can be remapped.
                foreach (var component in normalized[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
                {
                    // Win32 strips trailing spaces/dots; reject ambiguous names.
                    if (component.EndsWith(' ') || component.EndsWith('.'))
                        throw new IOException("Đường dẫn thư mục Equalizer APO không hợp lệ.");
                    current = Path.Combine(current, component);
                    PinDirectory(current);
                }
                _path = current;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private SafeFileHandle PinDirectory(string path)
        {
            var handle = Open(path, ReadAttributes, FileShare.Read, 3, OpenReparsePoint | BackupSemantics);
            try
            {
                var attributes = Attributes(handle);
                if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Thư mục Equalizer APO không được đi qua liên kết hoặc reparse point.");
                _directories.Add(handle);
                return handle;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        public (string Text, Encoding Encoding, FileSecurity Security)? Read(string name)
        {
            var path = LeafPath(name);
            using var handle = CreateFile(path, 0x80000000, FileShare.Read, IntPtr.Zero, 3, OpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == 2)
                    return null;
                throw FileError(error);
            }

            ValidateFile(handle);
            using var stream = new FileStream(handle, FileAccess.Read);
            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            var security = new FileSecurity();
            security.SetSecurityDescriptorBinaryForm(stream.GetAccessControl().GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            return (text, reader.CurrentEncoding, security);
        }

        public void Write(string name, string text, Encoding encoding)
        {
            var existing = Read(name);
            if (existing is { } unchanged && unchanged.Text == text)
                return;

            var destination = LeafPath(name);
            var temporary = LeafPath($"VolumeControlApp-{Guid.NewGuid():N}.tmp", temporary: true);
            using var handle = Open(temporary, 0x40000000 | 0x40000 | ReadAttributes | DeleteAccess, FileShare.Read, 1, OpenReparsePoint);
            var published = false;
            FileStream? stream = null;
            try
            {
                ValidateFile(handle);
                // Keep the handle alive throughout publication. No reopen by temporary pathname.
                stream = new FileStream(handle, FileAccess.Write);
                var preamble = encoding.GetPreamble();
                stream.Write(preamble);
                stream.Write(encoding.GetBytes(text));
                stream.Flush(flushToDisk: true);
                if (existing is { } previous)
                    stream.SetAccessControl(previous.Security);
                Rename(handle, destination);
                published = true;
            }
            finally
            {
                try
                {
                    if (!published && !handle.IsClosed)
                    {
                        // Cleanup only the file we created, never a pathname another process can replace.
                        var disposition = Marshal.AllocHGlobal(4);
                        try
                        {
                            Marshal.WriteInt32(disposition, 1);
                            SetFileInformationByHandle(handle, 4, disposition, 4);
                        }
                        finally { Marshal.FreeHGlobal(disposition); }
                    }
                }
                finally { stream?.Dispose(); }
            }
        }

        private string LeafPath(string name, bool temporary = false)
        {
            if (name != "config.txt" && name != FilterFileName
                && !(temporary && name.StartsWith("VolumeControlApp-", StringComparison.Ordinal)
                    && name.EndsWith(".tmp", StringComparison.Ordinal) && Path.GetFileName(name) == name))
                throw new IOException("Tên tệp cấu hình không hợp lệ.");
            return Path.Combine(_path, name);
        }

        private static void ValidateFile(SafeFileHandle handle)
        {
            if ((Attributes(handle) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("Tệp cấu hình Equalizer APO không được là liên kết hoặc reparse point.");
            if (!GetFileInformationByHandleEx(handle, 1, out StandardInfo info, (uint)Marshal.SizeOf<StandardInfo>()))
                throw FileError(Marshal.GetLastWin32Error());
            if (info.NumberOfLinks != 1)
                throw new IOException("Tệp cấu hình Equalizer APO không được có hard link.");
        }

        private static FileAttributes Attributes(SafeFileHandle handle)
        {
            if (!GetFileInformationByHandleEx(handle, 9, out AttributeTagInfo info, (uint)Marshal.SizeOf<AttributeTagInfo>()))
                throw FileError(Marshal.GetLastWin32Error());
            return info.Attributes;
        }

        private static SafeFileHandle Open(string path, uint access, FileShare share, uint disposition, uint flags)
        {
            var handle = CreateFile(path, access, share, IntPtr.Zero, disposition, flags, IntPtr.Zero);
            if (!handle.IsInvalid)
                return handle;
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw FileError(error);
        }

        private static void Rename(SafeFileHandle handle, string destination)
        {
            var bytes = Encoding.Unicode.GetBytes(destination);
            var nameOffset = IntPtr.Size == 8 ? 20 : 12;
            var size = checked(nameOffset + bytes.Length + 2);
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(new byte[size], 0, buffer, size);
                Marshal.WriteInt32(buffer, 1); // FILE_RENAME_INFO.ReplaceIfExists
                Marshal.WriteInt32(buffer, nameOffset - 4, bytes.Length);
                Marshal.Copy(bytes, 0, IntPtr.Add(buffer, nameOffset), bytes.Length);
                if (!SetFileInformationByHandle(handle, 3, buffer, (uint)size))
                    throw FileError(Marshal.GetLastWin32Error());
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        private static IOException FileError(int error) => new("Không thể truy cập cấu hình Equalizer APO an toàn.", new Win32Exception(error));

        public void Dispose()
        {
            for (var index = _directories.Count - 1; index >= 0; index--)
                _directories[index].Dispose();
            _directories.Clear();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AttributeTagInfo
        {
            public FileAttributes Attributes;
            public uint ReparseTag;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StandardInfo
        {
            public long AllocationSize;
            public long EndOfFile;
            public uint NumberOfLinks;
            public byte DeletePending;
            public byte Directory;
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
            out AttributeTagInfo information, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
            out StandardInfo information, uint size);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, IntPtr information, uint size);
    }

    private static string CultureInvariant(FormattableString text) => FormattableString.Invariant(text);
}
