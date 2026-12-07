using System.IO;
using System.Runtime.InteropServices;

namespace MickCasa.App;

internal static class PhotoMail
{
    private const uint MapiDialog = 0x00000008;
    private const uint MapiLogonUi = 0x00000001;
    private const uint UserCanceled = 1;

    internal static void Compose(IntPtr owner, string path)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Compose");
        try
        {
            var attachment = new MapiFile
            {
                Position = uint.MaxValue,
                Path = path,
                Name = System.IO.Path.GetFileName(path)
            };
            IntPtr files = Marshal.AllocHGlobal(Marshal.SizeOf<MapiFile>());
            try
            {
                Marshal.StructureToPtr(attachment, files, false);
                try
                {
                    var message = new MapiMessage { FileCount = 1, Files = files };
                    uint result = MAPISendMailW(IntPtr.Zero, owner, ref message, MapiDialog | MapiLogonUi, 0);
                    if (result != 0 && result != UserCanceled)
                        throw new IOException($"A compatible default mail app must be configured to attach the photo (MAPI error {result}).");
                }
                finally { Marshal.DestroyStructure<MapiFile>(files); }
            }
            finally { Marshal.FreeHGlobal(files); }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    [DllImport("mapi32.dll", ExactSpelling = true)]
    private static extern uint MAPISendMailW(IntPtr session, IntPtr owner, ref MapiMessage message, uint flags, uint reserved);

    [StructLayout(LayoutKind.Sequential)]
    private struct MapiMessage
    {
        public uint Reserved;
        public IntPtr Subject, NoteText, MessageType, DateReceived, ConversationId;
        public uint Flags;
        public IntPtr Originator;
        public uint RecipientCount;
        public IntPtr Recipients;
        public uint FileCount;
        public IntPtr Files;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MapiFile
    {
        public uint Reserved, Flags, Position;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        public IntPtr FileType;
    }
}
