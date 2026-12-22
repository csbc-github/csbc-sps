using System.IO;

namespace ThreeDScan.Services;

/// <summary>監看資料夾（ContentsRoot/_monitor）的建立。</summary>
internal static class MonitorFolder
{
    /// <summary>建立資料夾；路徑無效或沒有權限時回 false 與原因，不讓主視窗因此無法開啟。</summary>
    /// <param name="directory">資料夾路徑。</param>
    /// <param name="error">失敗原因；成功為 null。</param>
    public static bool TryEnsure(string directory, out string? error)
    {
        try
        {
            Directory.CreateDirectory(directory);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }
}
