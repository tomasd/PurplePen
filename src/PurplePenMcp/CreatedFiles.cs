using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PurplePen.Mcp
{
    /// <summary>
    /// Remembers the files this server created, so that it overwrites only those, and only if nobody changed them since.
    /// </summary>
    public sealed class CreatedFiles
    {
        private readonly Dictionary<string, (long length, DateTime lastWrite)> files = new Dictionary<string, (long, DateTime)>(StringComparer.Ordinal);

        /// <summary>
        /// Remembers the current state of a file that was just written.
        /// </summary>
        public void Add(string fileName)
        {
            files[fileName] = GetState(fileName);
        }

        /// <summary>
        /// Throws a ToolException if any of the files exists and must not be overwritten.
        /// </summary>
        public void CheckCanWrite(IEnumerable<string> fileNames)
        {
            string[] existing = fileNames.Where(name => File.Exists(name) && !(files.TryGetValue(name, out (long, DateTime) state) && state == GetState(name))).ToArray();
            if (existing.Length > 0)
                throw new ToolException("These files already exist and will not be overwritten: " + string.Join("; ", existing));
        }

        private static (long, DateTime) GetState(string fileName)
        {
            FileInfo info = new FileInfo(fileName);
            return (info.Length, info.LastWriteTimeUtc);
        }
    }
}
