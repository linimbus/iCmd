using System.Text;

namespace iCmd.Core;

public static class LogStore
{
    public static string GetPath(string taskId) => Path.Combine(DataStore.LogsDir, taskId + ".log");

    public static bool Exists(string taskId) => File.Exists(GetPath(taskId));

    public static long GetLength(string taskId)
    {
        try
        {
            var info = new FileInfo(GetPath(taskId));
            return info.Exists ? info.Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static string ReadTail(string taskId, int maxBytes = 512 * 1024)
    {
        var path = GetPath(taskId);
        if (!File.Exists(path)) return "";

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - maxBytes);
            stream.Seek(start, SeekOrigin.Begin);

            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();

            if (start > 0)
            {
                var newline = text.IndexOf('\n');
                text = newline >= 0
                    ? "…（仅显示最近部分）\n\n" + text[(newline + 1)..]
                    : "…\n" + text;
            }

            return text;
        }
        catch (Exception ex)
        {
            return $"读取日志失败：{ex.Message}";
        }
    }

    public static bool Clear(string taskId)
    {
        try
        {
            var path = GetPath(taskId);
            if (!File.Exists(path)) return true;

            using var stream = new FileStream(path, FileMode.Truncate, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Delete(string taskId)
    {
        try
        {
            File.Delete(GetPath(taskId));
        }
        catch
        {
            // 日志被占用时保留，稍后可手动清理
        }
    }
}
