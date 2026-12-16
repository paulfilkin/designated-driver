using System.IO;
using DesignatedDriver.Core;

namespace DesignatedDriver.Services;

/// <summary>
/// Reads the start of the files that say what a PHP / WordPress repository is (issue 235): composer.json, style.css,
/// .wp-env.json and .php files near the root, as WordPressProject.HeadsWanted names them. A header is in the first
/// 8 KB, so no more is read. Used by the scan, and by set-up for a clone the scan only saw on GitHub.
/// </summary>
public static class HeadReader
{
    /// <summary>The heads by repository path; a file listed but gone or unreadable is left out.</summary>
    public static Dictionary<string, string> Read(string folder, IEnumerable<string> files)
    {
        var heads = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new char[WordPressProject.HeadLength];
        foreach (var path in WordPressProject.HeadsWanted(files))
        {
            try
            {
                using var reader = new StreamReader(Path.Combine(folder, path.Replace('/', '\\')));
                int read = reader.ReadBlock(buffer, 0, buffer.Length);
                heads[path] = new string(buffer, 0, read);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* not read: not known */ }
        }
        return heads;
    }
}
