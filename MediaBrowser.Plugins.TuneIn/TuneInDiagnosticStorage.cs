using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace MediaBrowser.Plugins.TuneIn
{
    internal sealed class TuneInDiagnosticStorage : IDisposable
    {
        private const uint ReadControl = 0x00020000, FileReadAttributes = 0x80, FileListDirectory = 0x1;
        private const uint GenericRead = 0x80000000, GenericAll = 0x10000000;
        private const uint WriteDac = 0x40000, WriteOwner = 0x80000;
        private const uint FileDeleteChild = 0x40, GenericWrite = 0x40000000;
        private const uint OpenExisting = 3, CreateNewDisposition = 1;
        private const uint FileFlagBackupSemantics = 0x02000000, FileFlagOpenReparsePoint = 0x00200000;
        private const uint FileAttributeDirectory = 0x10, FileAttributeReparsePoint = 0x400, FileAttributeNormal = 0x80;
        private const uint FileSupportsAcls = 0x8;
        private const uint ShareRead = 1, ShareWrite = 2, ShareDelete = 4;
        private const int ErrorFileNotFound = 2, ErrorPathNotFound = 3, ErrorAlreadyExists = 183, ErrorFileExists = 80;
        private const int LinuxPath = 0x200000, LinuxDirectory = 0x10000, LinuxNoFollow = 0x20000;
        private const int LinuxCloseOnExec = 0x80000, LinuxCreate = 0x40, LinuxExclusive = 0x80;
        private const int LinuxWriteOnly = 1, LinuxNonBlocking = 0x800, LinuxAtEmptyPath = 0x1000;
        private const int LinuxModeDirectory = 0x4000, LinuxModeRegular = 0x8000, LinuxModeSymlink = 0xA000;
        private const int LinuxModeTypeMask = 0xF000;
        private const uint StatxBasicStats = 0x7ff, StatxRequired = 0x30b;
        private const string PrivateSddl = "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;OW)";
        private const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

        private readonly string directory;
        private readonly SafeFileHandle directoryHandle;
        private readonly bool windows;

        private TuneInDiagnosticStorage(string directory, SafeFileHandle directoryHandle, bool windows)
        {
            this.directory = directory;
            this.directoryHandle = directoryHandle;
            this.windows = windows;
        }

        internal struct FileMetadata
        {
            internal long Length;
            internal bool LengthKnown;
            internal bool IsRegular;
            internal bool IsPrivate;
            internal ulong IdentityHigh;
            internal ulong IdentityLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            internal int Length;
            internal IntPtr SecurityDescriptor;
            [MarshalAs(UnmanagedType.Bool)]
            internal bool InheritHandle;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ByHandleFileInformation
        {
            internal uint FileAttributes;
            internal uint CreationTimeLow;
            internal uint CreationTimeHigh;
            internal uint LastAccessTimeLow;
            internal uint LastAccessTimeHigh;
            internal uint LastWriteTimeLow;
            internal uint LastWriteTimeHigh;
            internal uint VolumeSerialNumber;
            internal uint FileSizeHigh;
            internal uint FileSizeLow;
            internal uint NumberOfLinks;
            internal uint FileIndexHigh;
            internal uint FileIndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AclSizeInformation
        {
            internal uint AceCount;
            internal uint AclBytesInUse;
            internal uint AclBytesFree;
        }

        [StructLayout(LayoutKind.Explicit, Size = 256)]
        private struct LinuxStatx
        {
            [FieldOffset(0)] internal uint Mask;
            [FieldOffset(4)] internal uint BlockSize;
            [FieldOffset(8)] internal ulong Attributes;
            [FieldOffset(16)] internal uint LinkCount;
            [FieldOffset(20)] internal uint UserId;
            [FieldOffset(24)] internal uint GroupId;
            [FieldOffset(28)] internal ushort Mode;
            [FieldOffset(32)] internal ulong Inode;
            [FieldOffset(40)] internal ulong Size;
            [FieldOffset(48)] internal ulong Blocks;
            [FieldOffset(56)] internal ulong AttributesMask;
            [FieldOffset(136)] internal uint DeviceMajor;
            [FieldOffset(140)] internal uint DeviceMinor;
        }

        internal static TuneInDiagnosticStorage Open(string path)
        {
            var fullPath = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return OpenWindows(fullPath);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return OpenLinux(fullPath);
            throw new IOException("Private diagnostic storage cannot be verified on this operating system. Use a supported local Windows or Linux filesystem.");
        }

        internal FileMetadata Inspect(string name)
        {
            ValidateName(name);
            return windows ? InspectWindows(name) : InspectLinux(name);
        }

        internal FileStream OpenRead(string name, FileMetadata expected, out long length)
        {
            ValidateName(name);
            if (windows) return OpenReadWindows(name, expected, out length);
            return OpenReadLinux(name, expected, out length);
        }

        internal FileStream CreateNew(string name)
        {
            ValidateName(name);
            return windows ? CreateNewWindows(name) : CreateNewLinux(name);
        }

        internal string[] EnumerateNames(string extension)
        {
            if (extension != ".json" && extension != ".tmp")
                throw new ArgumentException("Invalid diagnostic storage extension.", nameof(extension));
            if (!windows) return EnumerateLinuxNames(extension);
            return Directory.EnumerateFiles(directory, "*" + extension, SearchOption.TopDirectoryOnly)
                .Where(path => Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out _))
                .Select(Path.GetFileName).Take(65).ToArray();
        }

        internal void MoveNew(string source, string destination)
        {
            ValidateName(source);
            ValidateName(destination);
            if (windows)
            {
                if (!MoveFile(Path.Combine(directory, source), Path.Combine(directory, destination)))
                    throw WindowsFailure("Could not safely finalize the diagnostic pack.");
                return;
            }

            if (LinkAt(directoryHandle.DangerousGetHandle().ToInt32(), source,
                directoryHandle.DangerousGetHandle().ToInt32(), destination, 0) != 0)
                throw LinuxFailure("Could not safely finalize the diagnostic pack.");
            Delete(source);
        }

        internal void Delete(string name)
        {
            ValidateName(name);
            if (windows)
            {
                if (DeleteFile(Path.Combine(directory, name))) return;
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorFileNotFound || error == ErrorPathNotFound) return;
                throw WindowsFailure("Could not remove a diagnostic storage entry.", error);
            }

            if (UnlinkAt(directoryHandle.DangerousGetHandle().ToInt32(), name, 0) == 0) return;
            var unixError = Marshal.GetLastWin32Error();
            if (unixError == 2) return;
            throw LinuxFailure("Could not remove a diagnostic storage entry.", unixError);
        }

        public void Dispose() => directoryHandle.Dispose();

        private static TuneInDiagnosticStorage OpenLinux(string path)
        {
            var root = Path.GetPathRoot(path);
            var current = OpenLinuxDirectory(root);
            try
            {
                VerifyLinuxDirectory(GetLinuxStat(current, true), false);
                var parts = path.Substring(root.Length).Split(new[] { Path.DirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                for (var index = 0; index < parts.Length; index++)
                {
                    var final = index == parts.Length - 1;
                    var child = OpenAt(current.DangerousGetHandle().ToInt32(), parts[index],
                        LinuxPath | LinuxDirectory | LinuxNoFollow | LinuxCloseOnExec);
                    if (child < 0 && final && Marshal.GetLastWin32Error() == 2)
                    {
                        if (MakeDirectoryAt(current.DangerousGetHandle().ToInt32(), parts[index], 448) == 0)
                        {
                            child = OpenAt(current.DangerousGetHandle().ToInt32(), parts[index],
                                LinuxPath | LinuxDirectory | LinuxNoFollow | LinuxCloseOnExec);
                        }
                        else if (Marshal.GetLastWin32Error() == 17)
                        {
                            child = OpenAt(current.DangerousGetHandle().ToInt32(), parts[index],
                                LinuxPath | LinuxDirectory | LinuxNoFollow | LinuxCloseOnExec);
                        }
                    }
                    if (child < 0) throw LinuxFailure("Could not open private diagnostic storage.");
                    var next = new SafeFileHandle((IntPtr)child, true);
                    try
                    {
                        var stat = GetLinuxStat(next, !final);
                        VerifyLinuxDirectory(stat, final);
                        current.Dispose();
                        current = next;
                        next = null;
                    }
                    finally { next?.Dispose(); }
                }
                if (parts.Length == 0)
                    throw new IOException("The filesystem root cannot be used for diagnostic storage.");
                var result = new TuneInDiagnosticStorage(path, current, false);
                current = null;
                return result;
            }
            finally { current?.Dispose(); }
        }

        private static SafeFileHandle OpenLinuxDirectory(string path)
        {
            var descriptor = Open(path, LinuxPath | LinuxDirectory | LinuxNoFollow | LinuxCloseOnExec);
            if (descriptor < 0) throw LinuxFailure("Could not open private diagnostic storage.");
            return new SafeFileHandle((IntPtr)descriptor, true);
        }

        private static void VerifyLinuxDirectory(LinuxStatx stat, bool final)
        {
            if ((stat.Mode & LinuxModeTypeMask) != LinuxModeDirectory)
                throw new IOException("Diagnostic storage path contains a non-directory or symbolic link.");
            if (final)
            {
                if (stat.UserId != GetEffectiveUserId() || (stat.Mode & 0x3f) != 0)
                    throw new IOException("The existing diagnostic storage directory is not private. Its permissions were not changed; restrict it to its owner before retrying.");
                return;
            }

            var writableByOthers = (stat.Mode & 0x12) != 0;
            var sticky = (stat.Mode & 0x200) != 0;
            if ((stat.UserId != GetEffectiveUserId() && stat.UserId != 0) || (writableByOthers && !sticky))
                throw new IOException("A parent of diagnostic storage can be changed by other users. Secure the parent directory before retrying.");
        }

        private static TuneInDiagnosticStorage OpenWindows(string path)
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                throw new IOException("Private diagnostic storage cannot be verified on a network share. Configure a local Windows filesystem.");
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) throw new IOException("Private diagnostic storage requires an absolute local path.");
            if (GetDriveType(root) == 4)
                throw new IOException("Private diagnostic storage cannot be verified on a network drive. Configure a local Windows filesystem.");
            if (!GetVolumeInformation(root, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out var fileSystemFlags,
                new StringBuilder(32), 32) || (fileSystemFlags & FileSupportsAcls) == 0)
                throw new IOException("The diagnostic storage filesystem does not support verifiable access controls.");
            var current = OpenWindowsDirectory(root);
            try
            {
                VerifyWindowsAcl(current.Handle, false);
                var parts = path.Substring(root.Length).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                    StringSplitOptions.RemoveEmptyEntries);
                for (var index = 0; index < parts.Length - 1; index++)
                {
                    var nextPath = Path.Combine(current.Path ?? root, parts[index]);
                    current.Dispose();
                    current = OpenWindowsDirectory(nextPath);
                    VerifyWindowsAcl(current.Handle, false);
                }

                if (parts.Length == 0) throw new IOException("The filesystem root cannot be used for diagnostic storage.");
                var directory = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                CreateWindowsDirectory(directory);
                var handle = OpenWindowsDirectory(directory);
                try
                {
                    VerifyWindowsAcl(handle.Handle, true);
                    var storage = new TuneInDiagnosticStorage(directory, handle.Handle, true);
                    handle.Handle = null;
                    return storage;
                }
                finally { handle.Dispose(); }
            }
            finally { current?.Dispose(); }
        }

        private sealed class WindowsDirectory : IDisposable
        {
            internal string Path;
            internal SafeFileHandle Handle;
            public void Dispose() => Handle?.Dispose();
        }

        private static bool CreateWindowsDirectory(string path)
        {
            var securityDescriptor = CreatePrivateSecurityDescriptor();
            try
            {
                var attributes = new SecurityAttributes
                {
                    Length = Marshal.SizeOf(typeof(SecurityAttributes)),
                    SecurityDescriptor = securityDescriptor
                };
                if (CreateDirectory(path, ref attributes)) return true;
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorAlreadyExists || error == ErrorFileExists) return false;
                throw WindowsFailure("Could not create private diagnostic storage.", error);
            }
            finally { LocalFree(securityDescriptor); }
        }

        private static WindowsDirectory OpenWindowsDirectory(string path)
        {
            var handle = CreateFile(path, FileListDirectory | FileReadAttributes | ReadControl,
                ShareRead | ShareWrite | ShareDelete, IntPtr.Zero, OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorPathNotFound)
                    throw new IOException("The parent directory for diagnostic storage does not exist.");
                throw WindowsFailure("Could not open private diagnostic storage.", error);
            }

            try
            {
                if (!GetFileInformationByHandle(handle, out var information))
                    throw WindowsFailure("Could not verify the diagnostic storage directory.");
                if ((information.FileAttributes & FileAttributeDirectory) == 0
                    || (information.FileAttributes & FileAttributeReparsePoint) != 0)
                    throw new IOException("Diagnostic storage path contains a non-directory or reparse point.");
                return new WindowsDirectory { Path = path, Handle = handle };
            }
            catch { handle.Dispose(); throw; }
        }

        private FileMetadata InspectWindows(string name)
        {
            using (var handle = OpenWindowsFile(name, FileReadAttributes | ReadControl))
            {
                if (!GetFileInformationByHandle(handle, out var information))
                    throw WindowsFailure("Could not inspect a diagnostic storage entry.");
                var reparse = (information.FileAttributes & FileAttributeReparsePoint) != 0;
                var directory = (information.FileAttributes & FileAttributeDirectory) != 0;
                var metadata = new FileMetadata
                {
                    Length = ((long)information.FileSizeHigh << 32) | information.FileSizeLow,
                    LengthKnown = true,
                    IsRegular = !reparse && !directory && GetFileType(handle) == 1,
                    IdentityHigh = information.VolumeSerialNumber,
                    IdentityLow = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow
                };
                if (metadata.IsRegular)
                {
                    try { metadata.IsPrivate = VerifyWindowsAcl(handle, true); }
                    catch (IOException) { metadata.IsPrivate = false; }
                }
                return metadata;
            }
        }

        private FileStream OpenReadWindows(string name, FileMetadata expected, out long length)
        {
            var handle = OpenWindowsFile(name, GenericRead | ReadControl);
            try
            {
                if (!GetFileInformationByHandle(handle, out var information))
                    throw WindowsFailure("Could not verify a saved diagnostic pack.");
                var identity = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
                if ((information.FileAttributes & (FileAttributeReparsePoint | FileAttributeDirectory)) != 0
                    || information.VolumeSerialNumber != expected.IdentityHigh || identity != expected.IdentityLow)
                    throw new IOException("A diagnostic storage entry changed while it was being read.");
                VerifyWindowsAcl(handle, true);
                length = ((long)information.FileSizeHigh << 32) | information.FileSizeLow;
                return new FileStream(handle, FileAccess.Read);
            }
            catch { handle.Dispose(); throw; }
        }

        private FileStream CreateNewWindows(string name)
        {
            var securityDescriptor = CreatePrivateSecurityDescriptor();
            SafeFileHandle handle = null;
            try
            {
                var attributes = new SecurityAttributes
                {
                    Length = Marshal.SizeOf(typeof(SecurityAttributes)),
                    SecurityDescriptor = securityDescriptor
                };
                handle = CreateFile(Path.Combine(directory, name), GenericRead | GenericWrite,
                    ShareRead, ref attributes, CreateNewDisposition, FileAttributeNormal | FileFlagOpenReparsePoint, IntPtr.Zero);
                if (handle.IsInvalid) throw WindowsFailure("Could not create a private diagnostic pack.");
                if (!GetFileInformationByHandle(handle, out var information)
                    || (information.FileAttributes & (FileAttributeReparsePoint | FileAttributeDirectory)) != 0)
                    throw WindowsFailure("Could not verify the newly created diagnostic pack.");
                VerifyWindowsAcl(handle, true);
                var stream = new FileStream(handle, FileAccess.Write);
                handle = null;
                return stream;
            }
            finally
            {
                handle?.Dispose();
                LocalFree(securityDescriptor);
            }
        }

        private SafeFileHandle OpenWindowsFile(string name, uint access)
        {
            var handle = CreateFile(Path.Combine(directory, name), access, ShareRead | ShareWrite | ShareDelete,
                IntPtr.Zero, OpenExisting, FileFlagOpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw WindowsFailure("Could not safely open a diagnostic storage entry.");
            }
            return handle;
        }

        private static bool VerifyWindowsAcl(SafeFileHandle handle, bool privateObject)
        {
            var status = GetSecurityInfo(handle, 1, 0x5, out var owner, out _, out var dacl, out _, out var descriptor);
            if (status != 0 || descriptor == IntPtr.Zero || dacl == IntPtr.Zero || owner == IntPtr.Zero)
            {
                if (descriptor != IntPtr.Zero) LocalFree(descriptor);
                throw new IOException("Could not read the diagnostic storage access control list (Windows error " + status + ").");
            }

            IntPtr systemSid = IntPtr.Zero, administratorsSid = IntPtr.Zero, ownerRightsSid = IntPtr.Zero;
            IntPtr currentUserSid = IntPtr.Zero, trustedInstallerSid = IntPtr.Zero;
            try
            {
                systemSid = Sid("S-1-5-18");
                administratorsSid = Sid("S-1-5-32-544");
                ownerRightsSid = Sid("S-1-3-4");
                currentUserSid = CurrentUserSid();
                trustedInstallerSid = Sid(TrustedInstallerSid);
                var trustedOwner = EqualSid(owner, currentUserSid) || EqualSid(owner, systemSid)
                    || EqualSid(owner, administratorsSid) || EqualSid(owner, trustedInstallerSid);
                if (!trustedOwner)
                    throw new IOException("A diagnostic storage directory or its parent is owned by an untrusted account.");
                if (!GetAclInformation(dacl, out var aclInfo, (uint)Marshal.SizeOf(typeof(AclSizeInformation)), 2))
                    throw WindowsFailure("Could not read diagnostic storage access control entries.");
                for (uint index = 0; index < aclInfo.AceCount; index++)
                {
                    if (!GetAce(dacl, index, out var ace)) throw WindowsFailure("Could not verify private diagnostic storage permissions.");
                    if ((Marshal.ReadByte(ace, 1) & 0x08) != 0) continue;
                    var type = Marshal.ReadByte(ace);
                    var mask = unchecked((uint)Marshal.ReadInt32(ace, 4));
                    var sidOffset = 8;
                    if (type == 5)
                    {
                        var flags = unchecked((uint)Marshal.ReadInt32(ace, 8));
                        sidOffset = 12 + ((flags & 1) != 0 ? 16 : 0) + ((flags & 2) != 0 ? 16 : 0);
                    }
                    else if (type == 9 || type == 11)
                        throw new IOException("Conditional access rules prevent verification of private diagnostic storage.");
                    else if (type != 0)
                    {
                        if (type == 1 || type == 2 || type == 3 || type == 6 || type == 7 || type == 8 || type == 17)
                            continue;
                        throw new IOException("Unsupported access rules prevent verification of private diagnostic storage.");
                    }

                    var aceSize = unchecked((ushort)Marshal.ReadInt16(ace, 2));
                    if (aceSize < sidOffset + 8)
                        throw new IOException("Malformed access rules prevent verification of private diagnostic storage.");
                    var sid = IntPtr.Add(ace, sidOffset);
                    if (!IsValidSid(sid) || GetLengthSid(sid) > aceSize - sidOffset)
                        throw new IOException("Malformed access rules prevent verification of private diagnostic storage.");
                    if (EqualSid(sid, owner) || EqualSid(sid, currentUserSid) || EqualSid(sid, systemSid)
                        || EqualSid(sid, administratorsSid) || EqualSid(sid, trustedInstallerSid)
                        || EqualSid(sid, ownerRightsSid)) continue;
                    if (privateObject || (mask & (FileDeleteChild | WriteDac | WriteOwner | GenericAll)) != 0)
                        throw new IOException(privateObject
                            ? "The existing diagnostic storage path is not private. Its permissions were not changed; restrict access to its owner, SYSTEM and Administrators before retrying."
                            : "A parent of diagnostic storage can be replaced or have its access rules changed by other users. Secure the parent directory before retrying.");
                }
                return true;
            }
            finally
            {
                if (ownerRightsSid != IntPtr.Zero) LocalFree(ownerRightsSid);
                if (trustedInstallerSid != IntPtr.Zero) LocalFree(trustedInstallerSid);
                if (currentUserSid != IntPtr.Zero) LocalFree(currentUserSid);
                if (administratorsSid != IntPtr.Zero) LocalFree(administratorsSid);
                if (systemSid != IntPtr.Zero) LocalFree(systemSid);
                LocalFree(descriptor);
            }
        }

        private static IntPtr Sid(string value)
        {
            if (!ConvertStringSidToSid(value, out var sid))
                throw WindowsFailure("Could not verify private diagnostic storage permissions.");
            return sid;
        }

        private static IntPtr CurrentUserSid()
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x8, out var token))
                throw WindowsFailure("Could not verify the current Windows user.");
            using (token)
            {
                GetTokenInformation(token, 1, IntPtr.Zero, 0, out var required);
                if (required <= 0) throw WindowsFailure("Could not verify the current Windows user.");
                var buffer = Marshal.AllocHGlobal(required);
                try
                {
                    if (!GetTokenInformation(token, 1, buffer, required, out _))
                        throw WindowsFailure("Could not verify the current Windows user.");
                    var tokenUser = Marshal.ReadIntPtr(buffer);
                    if (!ConvertSidToStringSid(tokenUser, out var text))
                        throw WindowsFailure("Could not verify the current Windows user.");
                    try { return Sid(Marshal.PtrToStringUni(text)); }
                    finally { LocalFree(text); }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }

        private static IntPtr CreatePrivateSecurityDescriptor()
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor(PrivateSddl, 1, out var descriptor, out _))
                throw WindowsFailure("Could not create private diagnostic storage permissions.");
            return descriptor;
        }

        private FileMetadata InspectLinux(string name)
        {
            var descriptor = OpenAt(directoryHandle.DangerousGetHandle().ToInt32(), name,
                LinuxPath | LinuxNoFollow | LinuxCloseOnExec);
            if (descriptor < 0) throw LinuxFailure("Could not inspect a diagnostic storage entry.");
            using (var handle = new SafeFileHandle((IntPtr)descriptor, true))
            {
                var stat = GetLinuxStat(handle);
                var type = stat.Mode & LinuxModeTypeMask;
                var metadata = new FileMetadata
                {
                    Length = stat.Size > long.MaxValue ? long.MaxValue : (long)stat.Size,
                    LengthKnown = true,
                    IsRegular = type == LinuxModeRegular,
                    IdentityHigh = ((ulong)stat.DeviceMajor << 32) | stat.DeviceMinor,
                    IdentityLow = stat.Inode
                };
                if (metadata.IsRegular)
                    metadata.IsPrivate = stat.UserId == GetEffectiveUserId() && (stat.Mode & 0x3f) == 0;
                else if (type != LinuxModeSymlink)
                    metadata.IsPrivate = false;
                return metadata;
            }
        }

        private FileStream OpenReadLinux(string name, FileMetadata expected, out long length)
        {
            var descriptor = OpenAt(directoryHandle.DangerousGetHandle().ToInt32(), name,
                LinuxCloseOnExec | LinuxNoFollow | LinuxNonBlocking);
            if (descriptor < 0) throw LinuxFailure("Could not safely open a diagnostic storage entry.");
            var handle = new SafeFileHandle((IntPtr)descriptor, true);
            try
            {
                var stat = GetLinuxStat(handle);
                if ((stat.Mode & LinuxModeTypeMask) != LinuxModeRegular
                    || stat.UserId != GetEffectiveUserId() || (stat.Mode & 0x3f) != 0
                    || (((ulong)stat.DeviceMajor << 32) | stat.DeviceMinor) != expected.IdentityHigh
                    || stat.Inode != expected.IdentityLow)
                    throw new IOException("A diagnostic storage entry changed or its privacy could not be verified.");
                length = stat.Size > long.MaxValue ? long.MaxValue : (long)stat.Size;
                return new FileStream(handle, FileAccess.Read);
            }
            catch { handle.Dispose(); throw; }
        }

        private FileStream CreateNewLinux(string name)
        {
            var descriptor = OpenAt(directoryHandle.DangerousGetHandle().ToInt32(), name,
                LinuxWriteOnly | LinuxCreate | LinuxExclusive | LinuxNoFollow | LinuxCloseOnExec, 384);
            if (descriptor < 0) throw LinuxFailure("Could not create a private diagnostic pack.");
            var handle = new SafeFileHandle((IntPtr)descriptor, true);
            try
            {
                var stat = GetLinuxStat(handle);
                if ((stat.Mode & LinuxModeTypeMask) != LinuxModeRegular
                    || stat.UserId != GetEffectiveUserId() || (stat.Mode & 0x3f) != 0)
                    throw new IOException("The newly created diagnostic pack is not private.");
                return new FileStream(handle, FileAccess.Write);
            }
            catch { handle.Dispose(); throw; }
        }

        private string[] EnumerateLinuxNames(string extension)
        {
            var descriptor = OpenAt(directoryHandle.DangerousGetHandle().ToInt32(), ".",
                LinuxDirectory | LinuxNoFollow | LinuxCloseOnExec);
            if (descriptor < 0) throw LinuxFailure("Could not enumerate diagnostic storage.");
            using (var handle = new SafeFileHandle((IntPtr)descriptor, true))
            {
                var original = GetLinuxStat(directoryHandle);
                var opened = GetLinuxStat(handle);
                VerifyLinuxDirectory(opened, true);
                if (original.DeviceMajor != opened.DeviceMajor || original.DeviceMinor != opened.DeviceMinor
                    || original.Inode != opened.Inode)
                    throw new IOException("The diagnostic storage directory changed while it was being opened.");
                try
                {
                    var directoryStream = FdOpenDir(descriptor);
                    if (directoryStream == IntPtr.Zero) throw LinuxFailure("Could not enumerate diagnostic storage.");
                    handle.SetHandleAsInvalid();
                    try
                    {
                        var names = new List<string>();
                        var expectedLength = 32 + extension.Length;
                        while (names.Count < 65)
                        {
                            Marshal.WriteInt32(ErrnoLocation(), 0);
                            var entry = ReadDir64(directoryStream);
                            if (entry == IntPtr.Zero)
                            {
                                var error = Marshal.GetLastWin32Error();
                                if (error != 0) throw LinuxFailure("Could not enumerate diagnostic storage.", error);
                                break;
                            }
                            var recordLength = unchecked((ushort)Marshal.ReadInt16(entry, 16));
                            if (recordLength < 19 + expectedLength + 1 || Marshal.ReadByte(entry, 18) == 4
                                || Marshal.ReadByte(entry, 19 + expectedLength) != 0) continue;
                            var chars = new char[expectedLength];
                            var ascii = true;
                            for (var index = 0; index < chars.Length; index++)
                            {
                                var value = Marshal.ReadByte(entry, 19 + index);
                                if (value == 0 || value > 127) { ascii = false; break; }
                                chars[index] = (char)value;
                            }
                            if (!ascii) continue;
                            var name = new string(chars);
                            if (name.EndsWith(extension, StringComparison.Ordinal)
                                && Guid.TryParseExact(name.Substring(0, 32), "N", out _))
                                names.Add(name);
                        }
                        return names.ToArray();
                    }
                    finally
                    {
                        if (CloseDir(directoryStream) != 0) throw LinuxFailure("Could not close diagnostic storage enumeration.");
                    }
                }
                catch (EntryPointNotFoundException error)
                {
                    throw new IOException("This Linux system cannot safely enumerate diagnostic storage.", error);
                }
            }
        }

        private static LinuxStatx GetLinuxStat(SafeFileHandle handle, bool allowOverlayAncestor = false)
        {
            VerifyLinuxFileSystem(handle, allowOverlayAncestor);
            try
            {
                if (Statx(handle.DangerousGetHandle().ToInt32(), string.Empty, LinuxAtEmptyPath,
                    StatxBasicStats, out var stat) != 0)
                    throw LinuxFailure("Could not verify private diagnostic storage.");
                if ((stat.Mask & StatxRequired) != StatxRequired)
                    throw new IOException("The filesystem did not provide the metadata required to verify private diagnostic storage.");
                return stat;
            }
            catch (EntryPointNotFoundException error)
            {
                throw new IOException("This Linux system cannot verify diagnostic storage metadata. Use a supported Linux system.", error);
            }
        }

        internal static void VerifyLinuxFileSystem(SafeFileHandle handle, bool allowOverlayAncestor = false)
        {
            var buffer = Marshal.AllocHGlobal(256);
            try
            {
                if (FStatFs(handle.DangerousGetHandle().ToInt32(), buffer) != 0)
                    throw LinuxFailure("Could not verify the diagnostic storage filesystem.");
                VerifyLinuxFileSystemType(unchecked((uint)Marshal.ReadIntPtr(buffer).ToInt64()), allowOverlayAncestor);
            }
            catch (EntryPointNotFoundException error)
            {
                throw new IOException("This Linux system cannot verify the diagnostic storage filesystem.", error);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        internal static void VerifyLinuxFileSystemType(uint type, bool allowOverlayAncestor = false)
        {
            if (type != 0xef53 && type != 0x58465342 && type != 0x9123683e && type != 0x01021994
                && !(allowOverlayAncestor && type == 0x794c7630))
                throw new IOException("Private diagnostic storage requires ext2/3/4, XFS, Btrfs or tmpfs for the storage directory and files; parents must use those filesystems or overlay. Network, FUSE and unknown filesystems are not supported.");
        }

        private static void ValidateName(string name)
        {
            if (string.IsNullOrEmpty(name) || name == "." || name == ".."
                || name.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, ':', '\0' }) >= 0)
                throw new ArgumentException("Invalid diagnostic storage entry name.", nameof(name));
        }

        private static IOException LinuxFailure(string message, int? error = null) =>
            new IOException(message + " (Linux error " + (error ?? Marshal.GetLastWin32Error()).ToString() + ").");

        private static IOException WindowsFailure(string message, int? error = null) =>
            new IOException(message + " (Windows error " + (error ?? Marshal.GetLastWin32Error()).ToString() + ").");

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr securityAttributes,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share, ref SecurityAttributes securityAttributes,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectory(string path, ref SecurityAttributes securityAttributes);

        [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode)]
        private static extern uint GetDriveType(string root);

        [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetVolumeInformation(string root, IntPtr volumeName, uint volumeNameSize,
            IntPtr volumeSerialNumber, IntPtr maximumComponentLength, out uint fileSystemFlags,
            StringBuilder fileSystemName, uint fileSystemNameSize);

        [DllImport("kernel32.dll", EntryPoint = "MoveFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFile(string existingPath, string newPath);

        [DllImport("kernel32.dll", EntryPoint = "DeleteFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DeleteFile(string path);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(SafeFileHandle handle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern uint GetSecurityInfo(SafeFileHandle handle, uint objectType, uint securityInfo,
            out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl, out IntPtr descriptor);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeFileHandle token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(SafeFileHandle token, int informationClass, IntPtr information,
            int informationLength, out int returnLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetAclInformation(IntPtr acl, out AclSizeInformation information, uint length, uint informationClass);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetAce(IntPtr acl, uint index, out IntPtr ace);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSidToSid(string value, out IntPtr sid);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertSidToStringSid(IntPtr sid, out IntPtr value);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string value, uint revision,
            out IntPtr descriptor, out uint size);

        [DllImport("advapi32.dll")]
        private static extern bool EqualSid(IntPtr first, IntPtr second);

        [DllImport("advapi32.dll")]
        private static extern bool IsValidSid(IntPtr sid);

        [DllImport("advapi32.dll")]
        private static extern uint GetLengthSid(IntPtr sid);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        private static extern int Open(string path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        private static extern int OpenAt(int directory, string path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        private static extern int OpenAt(int directory, string path, int flags, uint mode);

        [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
        private static extern int MakeDirectoryAt(int directory, string path, uint mode);

        [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
        private static extern int Statx(int directory, string path, int flags, uint mask, out LinuxStatx stat);

        [DllImport("libc", EntryPoint = "fstatfs", SetLastError = true)]
        private static extern int FStatFs(int descriptor, IntPtr buffer);

        [DllImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
        private static extern IntPtr FdOpenDir(int descriptor);

        [DllImport("libc", EntryPoint = "readdir64", SetLastError = true)]
        private static extern IntPtr ReadDir64(IntPtr directoryStream);

        [DllImport("libc", EntryPoint = "closedir", SetLastError = true)]
        private static extern int CloseDir(IntPtr directoryStream);

        [DllImport("libc", EntryPoint = "__errno_location")]
        private static extern IntPtr ErrnoLocation();

        [DllImport("libc", EntryPoint = "geteuid", SetLastError = true)]
        private static extern uint GetEffectiveUserId();

        [DllImport("libc", EntryPoint = "linkat", SetLastError = true)]
        private static extern int LinkAt(int oldDirectory, string oldPath, int newDirectory, string newPath, int flags);

        [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
        private static extern int UnlinkAt(int directory, string path, int flags);
    }
}
