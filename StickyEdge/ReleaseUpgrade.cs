using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace StickyEdge
{
    public static class ReleaseUpgrade
    {
        private const StringComparison PathComparison = StringComparison.OrdinalIgnoreCase;

        public static bool ShouldOffer(string source, Version? current, string target, Version? previous,
            IEnumerable<string> declinedPairs) =>
            current != null && previous != null && current > previous &&
            Path.IsPathFullyQualified(target) && target.EndsWith(".exe", PathComparison) &&
            !string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), PathComparison) &&
            !declinedPairs.Contains(PairKey(source, current, target, previous), StringComparer.OrdinalIgnoreCase);

        public static string PairKey(string source, Version current, string target, Version previous) =>
            $"{current}|{Path.GetFullPath(source)}|{previous}|{Path.GetFullPath(target)}";

        public static Version? ReadVersion(string path)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if (info.ProductName != "StickyEdge" || info.OriginalFilename != "StickyEdge.dll") return null;
                var version = ReleaseUpdates.RunningVersion(true, info.ProductVersion);
                return version != null && (info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) ==
                    (version.Major, version.Minor, version.Build) ? version : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
            {
                return null;
            }
        }

        public static bool IsSafeTarget(string path)
        {
            if (!Path.IsPathFullyQualified(path)) return false;
            try
            {
                string fullPath = Path.GetFullPath(path);
                if (fullPath.AsSpan(Path.GetPathRoot(fullPath)!.Length).Contains(':')) return false;
                if ((File.GetAttributes(fullPath) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                    return false;
                for (var directory = new FileInfo(fullPath).Directory; directory != null; directory = directory.Parent)
                    if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return false;

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (appData.Length == 0) return false;
                string protectedPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appData)) + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(protectedPrefix, PathComparison)) return false;

                // Resolve DOS aliases as well, including short names and substituted drives.
                using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var finalPath = new StringBuilder(32768);
                uint length = GetFinalPathNameByHandle(handle, finalPath, (uint)finalPath.Capacity, 0);
                if (length == 0 || length >= finalPath.Capacity) return false;
                string resolved = finalPath.ToString();
                string protectedDevicePrefix = protectedPrefix.StartsWith(@"\\", StringComparison.Ordinal)
                    ? @"\\?\UNC\" + protectedPrefix[2..] : @"\\?\" + protectedPrefix;
                return !resolved.StartsWith(protectedDevicePrefix, PathComparison);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return false;
            }
        }

        public static void Swap(string source, string target, Action<string> launch)
        {
            if (!IsSafeTarget(target)) throw new IOException("기존 실행 파일 경로를 안전하게 교체할 수 없습니다.");
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = target + ".old";
            try
            {
                File.Copy(source, temporary);
                var attributes = File.GetAttributes(temporary);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(temporary, attributes & ~FileAttributes.ReadOnly);
                // Keep an existing backup in place if an earlier upgrade did not finish.
                File.Move(target, backup);
                bool replacementPlaced = false;
                try
                {
                    File.Move(temporary, target);
                    replacementPlaced = true;
                    launch(target);
                }
                catch
                {
                    try { File.Move(backup, target, overwrite: replacementPlaced); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new IOException($"이전 실행 파일이 보관된 경로: {backup}\n{ex.Message}", ex);
                    }
                    throw;
                }
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }

        public static void RemoveReplacedFiles(string target, Version current)
        {
            if (!IsSafeTarget(target) || !IsSafeTarget(target + ".old")) return;
            const string prefix = "StickyEdge-v";
            const string suffix = "-user-guide-ko.pptx";
            foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(target)!, "StickyEdge-v*-user-guide-ko.pptx"))
            {
                string name = Path.GetFileName(path);
                if (name.StartsWith(prefix, PathComparison) && name.EndsWith(suffix, PathComparison) &&
                    ReleaseUpdates.RunningVersion(true, name[prefix.Length..^suffix.Length]) is { } version &&
                    version < current && IsSafeTarget(path))
                    File.Delete(path);
            }
            File.Delete(target + ".old");
        }

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint capacity, uint flags);
    }
}
