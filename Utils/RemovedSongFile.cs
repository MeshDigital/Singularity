using System;
using System.IO;

namespace Singularity.Utils;

/// <summary>
/// Removes a song file. On Windows it goes to the Recycle Bin, so a song removed by mistake can be
/// put back. Elsewhere, and on drives without a Recycle Bin, Windows' own rules apply and it is deleted.
/// </summary>
public static class RemovedSongFile
{
    public static void Remove(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Delete(path);
            return;
        }

        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
            path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
            Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
    }
}
