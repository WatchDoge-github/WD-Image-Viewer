using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

internal static class ShellFiles
{
    private const uint Silently = 0x0004;
    private const uint NoConfirmation = 0x0010;
    private const uint NoErrorUi = 0x0400;
    private const uint RecycleOnDelete = 0x00080000;
    private const uint EarlyFailure = 0x00100000;
    private const uint AddUndoRecord = 0x20000000;
    private static readonly Guid FileOperationClass = new Guid("3ad05575-8857-4850-9277-11b85bdb8e09");
    private static readonly Guid ShellItemInterface = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    public static void Reveal(string path)
    {
        EnsureFile(path);
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var startInfo = new ProcessStartInfo(explorer, "/select,\"" + path + "\"")
        {
            UseShellExecute = false
        };
        using (Process.Start(startInfo)) { }
    }

    public static void Recycle(string path, IntPtr owner)
    {
        EnsureFile(path);
        var iid = ShellItemInterface;
        IntPtr item;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item));
        IFileOperation operation = null;
        try
        {
            operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClass, true));
            operation.SetOwnerWindow(owner);
            operation.SetOperationFlags(Silently | NoConfirmation | NoErrorUi | RecycleOnDelete | EarlyFailure | AddUndoRecord);
            var result = new RecycleProgress();
            int status;
            bool aborted;
            IntPtr sink = Marshal.GetComInterfaceForObject(result, typeof(IFileOperationProgressSink));
            try
            {
                operation.DeleteItem(item, sink);
                status = operation.PerformOperations();
                operation.GetAnyOperationsAborted(out aborted);
            }
            finally
            {
                Marshal.Release(sink);
            }
            if (result.Refused)
                throw new IOException("Корзина недоступна для этого файла.");
            Marshal.ThrowExceptionForHR(result.Result);
            Marshal.ThrowExceptionForHR(status);
            if (aborted || !result.Recycled)
                throw new IOException("Windows не подтвердила перемещение в Корзину.");
        }
        finally
        {
            if (operation != null)
                Marshal.ReleaseComObject(operation);
            Marshal.Release(item);
        }
    }

    private static void EnsureFile(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
            throw new IOException("Выбранный путь указывает на папку.");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, out IntPtr item);

    // Keep the native vtable order, including methods this implementation does not call.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(IntPtr message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IntPtr item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IntPtr item, IntPtr name, IntPtr sink);
        void RenameItems(IntPtr items, IntPtr name);
        void MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        void MoveItems(IntPtr items, IntPtr folder);
        void CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
        void CopyItems(IntPtr items, IntPtr folder);
        void DeleteItem(IntPtr item, IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class RecycleProgress : IFileOperationProgressSink
    {
        private const uint RecycleIfPossible = 0x80;
        private const int Abort = unchecked((int)0x80004004);

        public bool Refused { get; private set; }
        public bool Recycled { get; private set; }
        public int Result { get; private set; }

        public int PreDeleteItem(uint flags, IntPtr item)
        {
            // Cancel before the shell can fall back to permanent deletion.
            if ((flags & RecycleIfPossible) != 0)
                return 0;
            Refused = true;
            return Abort;
        }

        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycledItem)
        {
            Result = result;
            Recycled = result >= 0 && recycledItem != IntPtr.Zero;
            return 0;
        }

        public int StartOperations() { return 0; }
        public int FinishOperations(int result) { return 0; }
        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) { return 0; }
        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) { return 0; }
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { return 0; }
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) { return 0; }
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { return 0; }
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created) { return 0; }
        public int PreNewItem(uint flags, IntPtr folder, IntPtr name) { return 0; }
        public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) { return 0; }
        public int UpdateProgress(uint total, uint completed) { return 0; }
        public int ResetTimer() { return 0; }
        public int PauseTimer() { return 0; }
        public int ResumeTimer() { return 0; }
    }
}

[ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
    [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);
    [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
    [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
    [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
    [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr created);
    [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
    [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycledItem);
    [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
    [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);
    [PreserveSig] int UpdateProgress(uint total, uint completed);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}
