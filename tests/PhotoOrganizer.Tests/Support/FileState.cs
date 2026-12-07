using System.Security.Cryptography;

namespace PhotoOrganizer.Tests.Support;

/// <summary>Every file under a folder with its size, times, attributes and a hash of its bytes, to show nothing changed.</summary>
public static class FileState
{
    public static List<string> Under(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .Select(f => $"{f.FullName}|{f.Length}|{f.CreationTimeUtc:O}|{f.LastWriteTimeUtc:O}|{f.Attributes}|{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f.FullName)))}")
            .Order(StringComparer.Ordinal)
            .ToList();
}
