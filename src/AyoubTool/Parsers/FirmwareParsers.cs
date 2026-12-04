using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using AyoubTool.Models;

namespace AyoubTool.Parsers;

/// <summary>
/// Native C# parser for MediaTek MTxxxx_Android_scatter.txt files.
/// </summary>
public static class ScatterParser
{
    public static List<PartitionItem> Parse(string scatterPath)
    {
        var items = new List<PartitionItem>();
        if (!File.Exists(scatterPath)) return items;

        string dir = Path.GetDirectoryName(scatterPath) ?? string.Empty;
        string[] lines = File.ReadAllLines(scatterPath);

        string? partName = null;
        string? fileName = null;
        string? startAddr = null;
        string? partSize = null;
        bool isDownload = false;

        void Flush()
        {
            if (string.IsNullOrWhiteSpace(partName)) return;
            string fullFile = (!string.IsNullOrWhiteSpace(fileName) && !fileName.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                ? Path.Combine(dir, fileName.Trim())
                : string.Empty;

            bool exists = !string.IsNullOrEmpty(fullFile) && File.Exists(fullFile);
            items.Add(new PartitionItem
            {
                IsSelected = isDownload && exists,
                PartitionName = partName.Trim(),
                FilePath = exists ? fullFile : (fileName ?? "NONE").Trim(),
                StartAddress = startAddr?.Trim() ?? "0x0",
                SizeInfo = partSize?.Trim() ?? "-",
                LunOrType = isDownload ? "Download" : "Skip"
            });

            partName = null;
            fileName = null;
            startAddr = null;
            partSize = null;
            isDownload = false;
        }

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.StartsWith("- partition_index:"))
            {
                Flush();
                continue;
            }

            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            string key = line[..colon].Trim();
            string val = line[(colon + 1)..].Trim().Trim('"');

            switch (key)
            {
                case "partition_name":
                    partName = val;
                    break;
                case "file_name":
                    fileName = val;
                    break;
                case "linear_start_addr":
                case "physical_start_addr":
                    startAddr ??= val;
                    break;
                case "partition_size":
                    partSize = val;
                    break;
                case "is_download":
                    isDownload = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                    break;
            }
        }
        Flush();
        return items;
    }
}

/// <summary>
/// Native C# parser for Qualcomm Firehose rawprogram*.xml files.
/// </summary>
public static class RawProgramXmlParser
{
    public static List<PartitionItem> Parse(string xmlPath)
    {
        var items = new List<PartitionItem>();
        if (!File.Exists(xmlPath)) return items;

        string dir = Path.GetDirectoryName(xmlPath) ?? string.Empty;
        var doc = XDocument.Load(xmlPath);

        foreach (var elem in doc.Descendants("program"))
        {
            string label = elem.Attribute("label")?.Value ?? "unknown";
            string filename = elem.Attribute("filename")?.Value ?? string.Empty;
            string startSector = elem.Attribute("start_sector")?.Value ?? "0";
            string numSectors = elem.Attribute("num_partition_sectors")?.Value ?? "0";
            string lun = elem.Attribute("physical_partition_number")?.Value ?? "0";
            string sizeKb = elem.Attribute("size_in_KB")?.Value ?? "-";

            string fullPath = string.IsNullOrWhiteSpace(filename) ? string.Empty : Path.Combine(dir, filename);
            bool hasFile = !string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath);

            items.Add(new PartitionItem
            {
                IsSelected = hasFile,
                PartitionName = label,
                FilePath = hasFile ? fullPath : filename,
                StartAddress = $"Sector {startSector}",
                SizeInfo = sizeKb != "-" ? $"{sizeKb} KB ({numSectors} sec)" : $"{numSectors} sec",
                LunOrType = $"LUN {lun}"
            });
        }
        return items;
    }
}

/// <summary>
/// Native binary C# parser and extractor for Huawei UPDATE.APP packages (Magic: 0x55AA5AA5).
/// </summary>
public static class HuaweiUpdateAppParser
{
    private const uint MagicHeader = 0xA55AAA55; // Little-endian 55 AA 5A A5

    public static List<PartitionItem> Parse(string updateAppPath)
    {
        var items = new List<PartitionItem>();
        if (!File.Exists(updateAppPath)) return items;

        using var fs = new FileStream(updateAppPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var br = new BinaryReader(fs);

        long fileLen = fs.Length;
        // Skip initial 92-byte file header if present, then scan for 0x55AA5AA5 markers
        fs.Seek(Math.Min(92, fileLen), SeekOrigin.Begin);

        while (fs.Position + 96 <= fileLen)
        {
            long pos = fs.Position;
            uint magic = br.ReadUInt32();
            if (magic != MagicHeader)
            {
                // Align to 4-byte boundary and continue scanning
                long next = (pos + 4) & ~3L;
                if (next <= pos) next = pos + 4;
                if (next + 96 > fileLen) break;
                fs.Seek(next, SeekOrigin.Begin);
                continue;
            }

            uint headerSize = br.ReadUInt32();
            uint unknown1 = br.ReadUInt32();
            byte[] hwId = br.ReadBytes(8);
            uint fileSeq = br.ReadUInt32();
            uint dataSize = br.ReadUInt32();
            byte[] dateBytes = br.ReadBytes(16);
            byte[] timeBytes = br.ReadBytes(16);
            byte[] nameBytes = br.ReadBytes(16);

            string partName = Encoding.ASCII.GetString(nameBytes).TrimEnd('\0').Trim();
            if (string.IsNullOrWhiteSpace(partName)) partName = $"PART_{items.Count}";

            long dataOffset = pos + headerSize;
            if (dataOffset < 0 || dataOffset + dataSize > fileLen) break;

            items.Add(new PartitionItem
            {
                IsSelected = !partName.Contains("CRC", StringComparison.OrdinalIgnoreCase) &&
                             !partName.Contains("SHA256", StringComparison.OrdinalIgnoreCase) &&
                             !partName.Contains("VERLIST", StringComparison.OrdinalIgnoreCase),
                PartitionName = partName,
                FilePath = $"{partName.ToLowerInvariant()}.img",
                StartAddress = $"0x{dataOffset:X8}",
                SizeInfo = FormatBytes(dataSize),
                LunOrType = "UPDATE.APP",
                OffsetBytes = dataOffset,
                LengthBytes = dataSize
            });

            long nextPos = dataOffset + dataSize;
            long rem = nextPos % 4;
            if (rem != 0) nextPos += (4 - rem);
            if (nextPos >= fileLen) break;
            fs.Seek(nextPos, SeekOrigin.Begin);
        }

        return items;
    }

    public static async Task<List<string>> ExtractSelectedAsync(
        string updateAppPath,
        IEnumerable<PartitionItem> partitions,
        string outputDir,
        Action<string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(outputDir);
        var selected = partitions.Where(p => p.IsSelected && p.LengthBytes > 0).ToList();
        var extractedFiles = new List<string>();
        int done = 0;

        using var fs = new FileStream(updateAppPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] buffer = new byte[1024 * 1024];

        foreach (var part in selected)
        {
            ct.ThrowIfCancellationRequested();
            string outFile = Path.Combine(outputDir, $"{part.PartitionName.ToLowerInvariant()}.img");
            log($"استخراج القسم {part.PartitionName} ({part.SizeInfo}) -> {Path.GetFileName(outFile)}");

            fs.Seek(part.OffsetBytes, SeekOrigin.Begin);
            await using var outFs = new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.None);

            long remaining = part.LengthBytes;
            while (remaining > 0)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(buffer.Length, remaining);
                int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct);
                if (read <= 0) break;
                await outFs.WriteAsync(buffer.AsMemory(0, read), ct);
                remaining -= read;
            }

            extractedFiles.Add(outFile);
            done++;
            progress((int)(done * 100.0 / Math.Max(1, selected.Count)));
        }

        return extractedFiles;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):0.##} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):0.##} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes} B";
    }
}

/// <summary>
/// Native binary C# parser and unpacker for Spreadtrum/Unisoc .pac firmware packages.
/// </summary>
public static class SprdPacParser
{
    public static (string ProductName, string FirmwareVersion, List<PartitionItem> Partitions) Parse(string pacPath)
    {
        var items = new List<PartitionItem>();
        if (!File.Exists(pacPath)) return ("Unknown", "-", items);

        using var fs = new FileStream(pacPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var br = new BinaryReader(fs);

        if (fs.Length < 2124) return ("Invalid PAC", "-", items);

        // PAC Header layout (UTF-16LE strings):
        // 0x000: szVersion (48 bytes = 24 wchar)
        // 0x030: dwSize (4 bytes)
        // 0x034: szPrdName (512 bytes = 256 wchar)
        // 0x234: szPrdVersion (512 bytes = 256 wchar)
        // 0x434: nFileCount (4 bytes)
        // 0x438: dwFileOffset (4 bytes)
        string version = ReadUnicodeString(br.ReadBytes(48));
        uint totalSize = br.ReadUInt32();
        string prdName = ReadUnicodeString(br.ReadBytes(512));
        string prdVersion = ReadUnicodeString(br.ReadBytes(512));
        int fileCount = br.ReadInt32();
        uint fileTableOffset = br.ReadUInt32();

        if (fileCount <= 0 || fileCount > 512 || fileTableOffset >= fs.Length)
            return (prdName, prdVersion, items);

        fs.Seek(fileTableOffset, SeekOrigin.Begin);

        for (int i = 0; i < fileCount; i++)
        {
            if (fs.Position + 2580 > fs.Length) break;
            long entryStart = fs.Position;

            uint structSize = br.ReadUInt32();
            string fileId = ReadUnicodeString(br.ReadBytes(512));
            string fileName = ReadUnicodeString(br.ReadBytes(512));
            string fileFlag = ReadUnicodeString(br.ReadBytes(512)); // szFileName2 / path
            uint fileSize = br.ReadUInt32();
            uint nFileFlag = br.ReadUInt32();
            uint nCheckFlag = br.ReadUInt32();
            uint dwDataOffset = br.ReadUInt32();
            uint dwCanOmitFlag = br.ReadUInt32();
            uint dwAddrNum = br.ReadUInt32();
            uint dwAddr0 = br.ReadUInt32();

            long nextEntry = entryStart + (structSize > 0 ? structSize : 2580);
            if (nextEntry > fs.Length) break;
            fs.Seek(nextEntry, SeekOrigin.Begin);

            if (fileSize == 0 || string.IsNullOrWhiteSpace(fileName)) continue;

            items.Add(new PartitionItem
            {
                IsSelected = true,
                PartitionName = string.IsNullOrWhiteSpace(fileId) ? Path.GetFileNameWithoutExtension(fileName) : fileId,
                FilePath = fileName,
                StartAddress = dwAddr0 > 0 ? $"0x{dwAddr0:X8}" : $"0x{dwDataOffset:X8}",
                SizeInfo = $"{fileSize / (1024.0 * 1024):0.##} MB",
                LunOrType = "PAC",
                OffsetBytes = dwDataOffset,
                LengthBytes = fileSize
            });
        }

        return (prdName, prdVersion, items);
    }

    public static async Task<string> UnpackSelectedAsync(
        string pacPath,
        IEnumerable<PartitionItem> partitions,
        string outputDir,
        Action<string> log,
        Action<int> progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(outputDir);
        var selected = partitions.Where(p => p.IsSelected && p.LengthBytes > 0).ToList();
        int done = 0;

        using var fs = new FileStream(pacPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] buffer = new byte[1024 * 1024];

        foreach (var part in selected)
        {
            ct.ThrowIfCancellationRequested();
            string safeFile = Path.GetFileName(part.FilePath);
            if (string.IsNullOrWhiteSpace(safeFile)) safeFile = $"{part.PartitionName}.bin";
            string outPath = Path.Combine(outputDir, safeFile);

            log($"فك ملف PAC: {part.PartitionName} -> {safeFile}");
            fs.Seek(part.OffsetBytes, SeekOrigin.Begin);
            await using var outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None);

            long rem = part.LengthBytes;
            while (rem > 0)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(buffer.Length, rem);
                int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct);
                if (read <= 0) break;
                await outFs.WriteAsync(buffer.AsMemory(0, read), ct);
                rem -= read;
            }

            done++;
            progress((int)(done * 100.0 / Math.Max(1, selected.Count)));
        }
        return outputDir;
    }

    private static string ReadUnicodeString(byte[] bytes)
    {
        string s = Encoding.Unicode.GetString(bytes);
        int nullIdx = s.IndexOf('\0');
        return (nullIdx >= 0 ? s[..nullIdx] : s).Trim();
    }
}

/// <summary>
/// Parses Xiaomi Fastboot ROM flash_all*.bat scripts into structured fastboot steps.
/// </summary>
public static class XiaomiScriptParser
{
    private static readonly Regex FastbootFlashRegex = new(
        @"fastboot\s+.*?(flash|erase|oem|reboot)\s+(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<(string CommandType, string Arguments)> ParseScript(string scriptPath)
    {
        var steps = new List<(string, string)>();
        if (!File.Exists(scriptPath)) return steps;

        string baseDir = Path.GetDirectoryName(scriptPath) ?? string.Empty;
        foreach (string raw in File.ReadAllLines(scriptPath))
        {
            string line = raw.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("rem", StringComparison.OrdinalIgnoreCase) || line.StartsWith("::"))
                continue;

            // Remove trailing error checks like || @echo ... && exit /B 1
            int pipeIdx = line.IndexOf("||", StringComparison.Ordinal);
            if (pipeIdx > 0) line = line[..pipeIdx].Trim();

            var match = FastbootFlashRegex.Match(line);
            if (!match.Success) continue;

            string cmdType = match.Groups[1].Value.ToLowerInvariant();
            string args = match.Groups[2].Value
                .Replace("%~dp0", baseDir + Path.DirectorySeparatorChar)
                .Replace("\"", "")
                .Trim();

            steps.Add((cmdType, args));
        }
        return steps;
    }
}

/// <summary>
/// Native C# parser for Samsung .tar / .tar.md5 firmware archives + MD5 trailer verification.
/// </summary>
public static class SamsungTarMd5Parser
{
    public static List<PartitionItem> ParseEntries(string tarPath)
    {
        var items = new List<PartitionItem>();
        if (!File.Exists(tarPath)) return items;

        using var fs = new FileStream(tarPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] header = new byte[512];

        while (fs.Position + 512 <= fs.Length)
        {
            int read = fs.Read(header, 0, 512);
            if (read < 512) break;

            // End of TAR archive = all zero block
            bool allZero = true;
            for (int i = 0; i < 512; i++)
            {
                if (header[i] != 0) { allZero = false; break; }
            }
            if (allZero) break;

            string name = Encoding.ASCII.GetString(header, 0, 100).TrimEnd('\0').Trim();
            string sizeOctal = Encoding.ASCII.GetString(header, 124, 12).TrimEnd('\0', ' ').Trim();
            if (string.IsNullOrWhiteSpace(name)) break;

            long size = 0;
            try { size = Convert.ToInt64(sizeOctal, 8); } catch { break; }

            long dataPos = fs.Position;
            items.Add(new PartitionItem
            {
                IsSelected = true,
                PartitionName = Path.GetFileNameWithoutExtension(name.Replace(".lz4", "")),
                FilePath = name,
                StartAddress = $"0x{dataPos:X8}",
                SizeInfo = $"{size / (1024.0 * 1024):0.##} MB",
                LunOrType = name.EndsWith(".lz4", StringComparison.OrdinalIgnoreCase) ? "LZ4" : "RAW",
                OffsetBytes = dataPos,
                LengthBytes = size
            });

            long blocks = (size + 511) / 512;
            long nextPos = dataPos + blocks * 512;
            if (nextPos > fs.Length) break;
            fs.Seek(nextPos, SeekOrigin.Begin);
        }

        return items;
    }

    public static async Task<(bool HasEmbeddedMd5, bool IsValid, string ComputedMd5, string ExpectedMd5)> VerifyTarMd5Async(
        string filePath, Action<int>? progress = null, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            long length = fs.Length;
            long hashLength = length;
            string expectedMd5 = string.Empty;
            bool hasTrailer = false;

            if (filePath.EndsWith(".md5", StringComparison.OrdinalIgnoreCase) && length > 64)
            {
                int tailSize = (int)Math.Min(512, length);
                fs.Seek(length - tailSize, SeekOrigin.Begin);
                byte[] tail = new byte[tailSize];
                fs.Read(tail, 0, tailSize);
                string tailStr = Encoding.ASCII.GetString(tail).TrimEnd('\0', '\r', '\n');
                int lastNl = tailStr.LastIndexOf('\n');
                string lastLine = (lastNl >= 0 ? tailStr[(lastNl + 1)..] : tailStr).Trim();
                var parts = lastLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && parts[0].Length == 32 && parts[0].All(c => Uri.IsHexDigit(c)))
                {
                    expectedMd5 = parts[0].ToLowerInvariant();
                    int lineBytes = Encoding.ASCII.GetByteCount(lastLine) + 1;
                    // Find exact start of MD5 line from end
                    int idx = tailStr.LastIndexOf(parts[0], StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        hashLength = (length - tailSize) + idx;
                        hasTrailer = true;
                    }
                }
            }

            fs.Seek(0, SeekOrigin.Begin);
            using var md5 = System.Security.Cryptography.MD5.Create();
            byte[] buf = new byte[1024 * 1024];
            long remaining = hashLength;
            long processed = 0;

            while (remaining > 0)
            {
                ct.ThrowIfCancellationRequested();
                int toRead = (int)Math.Min(buf.Length, remaining);
                int r = fs.Read(buf, 0, toRead);
                if (r <= 0) break;
                md5.TransformBlock(buf, 0, r, null, 0);
                remaining -= r;
                processed += r;
                if (hashLength > 0) progress?.Invoke((int)(processed * 100 / hashLength));
            }
            md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            string computed = Convert.ToHexString(md5.Hash!).ToLowerInvariant();
            bool valid = !hasTrailer || computed.Equals(expectedMd5, StringComparison.OrdinalIgnoreCase);
            return (hasTrailer, valid, computed, expectedMd5);
        }, ct);
    }

    public static async Task<string> ComputeSha256Async(string filePath, Action<int>? progress = null, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] buf = new byte[1024 * 1024];
            long total = fs.Length;
            long done = 0;
            int r;
            while ((r = fs.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.TransformBlock(buf, 0, r, null, 0);
                done += r;
                if (total > 0) progress?.Invoke((int)(done * 100 / total));
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }, ct);
    }
}
