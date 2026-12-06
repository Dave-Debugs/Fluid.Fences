using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;

namespace DesktopFences.Core.Services
{
    public static class FenceVaultService
    {
        private static readonly FrozenSet<string> ReservedDeviceNames = new[]
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

        private static readonly SearchValues<char> InvalidFileNameChars =
            SearchValues.Create([.. Path.GetInvalidFileNameChars(), '/', '\\']);

        public static string SanitizeFenceId(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return Guid.NewGuid().ToString();

            ReadOnlySpan<char> trimmed = id.AsSpan().Trim();
            Span<char> buffer = trimmed.Length <= 256 ? stackalloc char[trimmed.Length] : new char[trimmed.Length];
            int count = 0;
            foreach (char ch in trimmed)
            {
                if (!InvalidFileNameChars.Contains(ch))
                    buffer[count++] = ch;
            }

            ReadOnlySpan<char> cleaned = buffer[..count].TrimEnd(['.', ' ']);
            if (cleaned.IsEmpty || cleaned.Equals(".", StringComparison.Ordinal) || cleaned.Equals("..", StringComparison.Ordinal))
            {
                return Guid.NewGuid().ToString();
            }

            int dotIndex = cleaned.IndexOf('.');
            ReadOnlySpan<char> baseName = dotIndex >= 0 ? cleaned[..dotIndex] : cleaned;
            foreach (string reserved in ReservedDeviceNames)
            {
                if (baseName.Equals(reserved, StringComparison.OrdinalIgnoreCase))
                    return Guid.NewGuid().ToString();
            }

            return new string(cleaned);
        }

        public static string GetStorageDirectory(string configFolder, string fenceId)
        {
            string sanitized = SanitizeFenceId(fenceId);
            return Path.Combine(configFolder, "Storage", sanitized);
        }

        public static bool IsInsideDirectory(string path, string directory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string fullDir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return fullPath.StartsWith(fullDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDirectChildOfDirectory(string path, string directory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                string? parent = Path.GetDirectoryName(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(parent)) return false;
                string fullParent = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string fullDir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return string.Equals(fullParent, fullDir, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string ResolveVaultCollision(string targetDirectory, string fileName, bool isDirectory = false)
        {
            string newPath = Path.Combine(targetDirectory, fileName);
            int counter = 1;

            while (File.Exists(newPath) || Directory.Exists(newPath))
            {
                if (isDirectory)
                {
                    newPath = Path.Combine(targetDirectory, $"{fileName} ({counter})");
                }
                else
                {
                    string nameOnly = Path.GetFileNameWithoutExtension(fileName);
                    string ext = Path.GetExtension(fileName);
                    newPath = Path.Combine(targetDirectory, $"{nameOnly} ({counter}){ext}");
                }
                counter++;
            }

            return newPath;
        }

        public static List<string> RestoreDesktopFiles(string storageDir, string desktopPath, out int failureCount)
        {
            failureCount = 0;
            List<string> restored = [];

            if (!Directory.Exists(storageDir)) return restored;

            var allEntries = Directory.GetFileSystemEntries(storageDir);
            foreach (string entry in allEntries)
            {
                bool isDir = Directory.Exists(entry);
                string fileName = Path.GetFileName(entry);
                string dest = ResolveVaultCollision(desktopPath, fileName, isDir);

                try
                {
                    if (isDir) Directory.Move(entry, dest);
                    else if (File.Exists(entry)) File.Move(entry, dest);
                    restored.Add(dest);
                }
                catch
                {
                    failureCount++;
                }
            }

            return restored;
        }
    }
}
