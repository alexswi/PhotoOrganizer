using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using PhotoOrganizer.Core;

namespace PhotoOrganizer.App;

/// <summary>
/// The real Recycle Bin, through the Windows shell (<c>SHFileOperation</c> with undo). Lives in the app, not in Core, so
/// no test can reach it: tests pass a recording stand-in to <see cref="PhotoLibrary.Open"/>.
/// </summary>
/// <remarks>
/// It never deletes a file for good. Only files on a fixed drive are sent (a network or removable drive has no Recycle
/// Bin, and the shell would delete them outright); if Windows still could not recycle a file (too large for the Recycle
/// Bin), it asks the photographer first, and a refusal leaves the file where it is. Either way the file is checked to be
/// gone afterwards, or the call throws.
/// </remarks>
sealed class WindowsRecycleBin : IRecycleBin
{
    public void Send(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException($"{full} is on a network drive, which has no Recycle Bin.");
        var root = Path.GetPathRoot(full)!;
        if (new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new IOException($"{full} is not on a fixed drive, which may have no Recycle Bin.");
        if (!File.Exists(full)) throw new FileNotFoundException("The file is not there.", full);

        // The shell's file operations want a single-threaded apartment; Clean-up runs on a pool thread.
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { Recycle(full); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();   // with the stack trace of the thread it came from
        if (File.Exists(full)) throw new IOException($"{full} was not sent to the Recycle Bin.");
    }

    static void Recycle(string full)
    {
        var operation = new ShFileOpStruct
        {
            wFunc = FO_DELETE,
            pFrom = full + "\0\0",   // a list of names ending with two nulls
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };
        int result = SHFileOperation(ref operation);
        if (result != 0) throw new IOException($"Windows could not send {full} to the Recycle Bin (error 0x{result:X}).");
        if (operation.fAnyOperationsAborted) throw new IOException($"Sending {full} to the Recycle Bin was stopped.");
    }

    const uint FO_DELETE = 0x0003;
    const ushort FOF_SILENT = 0x0004;
    const ushort FOF_NOCONFIRMATION = 0x0010;
    const ushort FOF_ALLOWUNDO = 0x0040;
    const ushort FOF_NOERRORUI = 0x0400;
    const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    static extern int SHFileOperation(ref ShFileOpStruct operation);
}
