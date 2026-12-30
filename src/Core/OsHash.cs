using System;
using System.IO;

namespace Emby.Plugin.ChapterDB.Core
{
    /// <summary>OpenSubtitles hash: file size plus the 64-bit little-endian sums of the first and last 64 KiB.</summary>
    public static class OsHash
    {
        private const int Block = 65536;

        public static string Compute(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                return Compute(stream);
            }
        }

        public static string Compute(Stream stream)
        {
            var length = stream.Length;
            unchecked
            {
                var sum = (ulong)length + Sum(stream, 0) + Sum(stream, Math.Max(0, length - Block));
                return sum.ToString("x16");
            }
        }

        private static ulong Sum(Stream stream, long offset)
        {
            stream.Seek(offset, SeekOrigin.Begin);
            var buffer = new byte[Block];
            var read = 0;
            int n;
            while (read < Block && (n = stream.Read(buffer, read, Block - read)) > 0) read += n;
            ulong sum = 0;
            for (var i = 0; i < read; i += 8)
            {
                ulong word = 0;
                for (var b = 7; b >= 0; b--) word = (word << 8) | buffer[i + b];
                unchecked { sum += word; }
            }

            return sum;
        }
    }
}
