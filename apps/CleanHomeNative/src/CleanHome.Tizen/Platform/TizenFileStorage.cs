using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CleanHome.Core.Abstractions;
using Tizen.Applications;

namespace CleanHome.Tizen.Platform
{
    public sealed class TizenFileStorage : IStorage
    {
        public string DataDirectory { get; }
        public string CacheDirectory { get; }
        public string ResourceDirectory { get; }

        public TizenFileStorage()
            : this(
                Application.Current.DirectoryInfo.Data,
                Application.Current.DirectoryInfo.Cache,
                Application.Current.DirectoryInfo.Resource)
        {
        }

        public TizenFileStorage(string dataDirectory, string cacheDirectory, string resourceDirectory)
        {
            DataDirectory = dataDirectory ?? string.Empty;
            CacheDirectory = cacheDirectory ?? string.Empty;
            ResourceDirectory = resourceDirectory ?? string.Empty;
        }

        public string ReadText(string relativeFileName)
        {
            var path = SafePath(DataDirectory, relativeFileName);
            if (path == null || !File.Exists(path)) return null;
            try
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch
            {
                return null;
            }
        }

        public bool WriteTextAtomic(string relativeFileName, string content)
        {
            var path = SafePath(DataDirectory, relativeFileName);
            if (path == null) return false;
            var tmpPath = path + ".tmp";
            try
            {
                if (!Directory.Exists(DataDirectory)) Directory.CreateDirectory(DataDirectory);
                File.WriteAllText(tmpPath, content ?? string.Empty, Encoding.UTF8);
                MoveIntoPlace(tmpPath, path);
                return true;
            }
            catch
            {
                TryDeleteFile(tmpPath);
                return false;
            }
        }

        public bool DeleteCacheFile(string relativeFileName)
        {
            var path = SafePath(CacheDirectory, relativeFileName);
            if (path == null) return false;
            return TryDeleteFile(path);
        }

        public string ReadResourceText(string relativeResourcePath)
        {
            var path = SafePath(ResourceDirectory, relativeResourcePath);
            if (path == null || !File.Exists(path)) return null;
            try
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch
            {
                return null;
            }
        }

        public IReadOnlyList<string> ListResourceFiles(string relativeSubDirectory, params string[] extensions)
        {
            var results = new List<string>();
            var dir = SafePath(ResourceDirectory, relativeSubDirectory);
            if (dir == null || !Directory.Exists(dir)) return results;
            try
            {
                var files = Directory.GetFiles(dir);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < files.Length; i++)
                {
                    if (extensions == null || extensions.Length == 0 || HasExtension(files[i], extensions))
                    {
                        results.Add(files[i]);
                    }
                }
            }
            catch
            {
                // Optional resource directory may be missing or unreadable.
            }
            return results;
        }

        private static bool HasExtension(string filePath, string[] extensions)
        {
            var ext = Path.GetExtension(filePath);
            for (var i = 0; i < extensions.Length; i++)
            {
                if (string.Equals(ext, extensions[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Replace target with a finished temp file so a crash mid-write never leaves a half file.
        public static void MoveIntoPlace(string tmpPath, string targetPath)
        {
            if (!File.Exists(targetPath))
            {
                File.Move(tmpPath, targetPath);
                return;
            }
            try
            {
                File.Replace(tmpPath, targetPath, null);
            }
            catch (IOException)
            {
                File.Delete(targetPath);
                File.Move(tmpPath, targetPath);
            }
        }

        // Path.Combine drops rootDir for a rooted path, so check the resolved path stays inside it.
        private static string SafePath(string rootDir, string relativePath)
        {
            if (string.IsNullOrEmpty(rootDir) || string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath)) return null;
            var root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(root, relativePath));
            return full.StartsWith(root, StringComparison.Ordinal) ? full : null;
        }

        private static bool TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
