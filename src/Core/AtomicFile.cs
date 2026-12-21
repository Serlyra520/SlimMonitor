namespace SlimMonitor.Core;

internal static class AtomicFile
{
    // 临时文件与目标位于同一目录。清理失败不能覆盖原始写入异常。
    internal static void Write(string path, Action<string> write)
    {
        string target = Path.GetFullPath(path);
        string tmp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            write(tmp);
            File.Move(tmp, target, true);
        }
        finally { Cleanup(tmp); }
    }

    internal static void Cleanup(string tmp)
    {
        try { File.Delete(tmp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { DiagnosticsLog.Write("Temp.Cleanup", ex); }
    }
}
