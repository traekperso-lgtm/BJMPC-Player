using System.Text.Json;

namespace BJMPCPlayer.Core;

public static class MediaIndex
{
    public static IEnumerable<string> UniquePaths(IEnumerable<string> paths) =>
        paths.Distinct(StringComparer.OrdinalIgnoreCase);

    public static void Save<T>(string path, IEnumerable<T> entries)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, entries);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
