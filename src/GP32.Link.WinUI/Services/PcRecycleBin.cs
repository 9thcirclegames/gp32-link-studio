using Microsoft.VisualBasic.FileIO;

namespace GP32.Link.WinUI.Services;

/// <summary>Deletes on the PC through the Recycle Bin, so a mirror that removes too much can be undone from Explorer.</summary>
internal static class PcRecycleBin
{
    public static void Delete(string path, bool isDirectory)
    {
        if (isDirectory)
            FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        else
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }
}
