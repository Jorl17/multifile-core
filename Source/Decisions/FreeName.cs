using System;
using System.IO;
using System.Text.RegularExpressions;

namespace NzbDrone.Core.Multifile.Decisions
{
    public static class FreeName
    {
        private static readonly Regex NumberRegex = new Regex(@" \[\d+\]$", RegexOptions.Compiled);

        /// <summary>
        /// Return the path when it is free, and otherwise the first free path with a
        /// number after the name, for example "Name [2].mkv".
        /// </summary>
        public static string ForPath(string path, Func<string, bool> isFree)
        {
            if (isFree(path))
            {
                return path;
            }

            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            var name = Path.GetFileNameWithoutExtension(path);
            var extension = Path.GetExtension(path);

            for (var number = 2; ; number++)
            {
                var candidate = Path.Combine(folder, $"{name} [{number}]{extension}");

                if (isFree(candidate))
                {
                    return candidate;
                }
            }
        }

        /// <summary>Return a name without extension and without the number that ForPath adds.</summary>
        public static string RemoveNumber(string name)
        {
            return NumberRegex.Replace(name, string.Empty);
        }
    }
}
