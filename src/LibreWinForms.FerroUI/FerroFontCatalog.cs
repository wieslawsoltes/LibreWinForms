// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Text;
using LibreWinForms.Platform;

namespace LibreWinForms.FerroUI;

/// <summary>
/// Portable system font catalog for <see cref="ManagedLibreFontDialogService"/> with zero ProGPU dependency.
/// Discovers installed TrueType/OpenType font families from standard OS font directories with a
/// guaranteed portable fallback baseline.
/// </summary>
public sealed class FerroFontCatalog : ILibreFontCatalog
{
    private static readonly string[] s_fallbackFamilies =
    [
        "DejaVu Sans",
        "DejaVu Sans Mono",
        "DejaVu Serif",
        "Liberation Mono",
        "Liberation Sans",
        "Liberation Serif",
        "Monospace",
        "Sans-Serif",
        "Segoe UI",
        "Serif",
    ];

    private readonly Lazy<ReadOnlyCollection<LibreFontFamilyInfo>> _families;

    public FerroFontCatalog()
    {
        _families = new Lazy<ReadOnlyCollection<LibreFontFamilyInfo>>(
            DiscoverFamilies,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public IReadOnlyList<LibreFontFamilyInfo> GetFamilies() => _families.Value;

    private static ReadOnlyCollection<LibreFontFamilyInfo> DiscoverFamilies()
    {
        SortedDictionary<string, FontFamilyAccumulator> found = new(StringComparer.OrdinalIgnoreCase);

        foreach (string directory in GetSystemFontDirectories())
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file);
                    if (!ext.Equals(".ttf", StringComparison.OrdinalIgnoreCase)
                        && !ext.Equals(".otf", StringComparison.OrdinalIgnoreCase)
                        && !ext.Equals(".ttc", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!TryRegisterOpenTypeFile(found, file))
                    {
                        RegisterFontFile(found, Path.GetFileNameWithoutExtension(file));
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        if (found.Count == 0)
        {
            foreach (string name in s_fallbackFamilies)
            {
                bool isMono = name.Contains("Mono", StringComparison.OrdinalIgnoreCase);
                found[name] = new FontFamilyAccumulator(name)
                {
                    HasRegular = true,
                    HasBold = true,
                    HasItalic = true,
                    HasBoldItalic = true,
                    IsFixedPitch = isMono,
                };
            }
        }

        LibreFontFamilyInfo[] result = new LibreFontFamilyInfo[found.Count];
        int index = 0;
        foreach (FontFamilyAccumulator acc in found.Values)
        {
            result[index++] = new LibreFontFamilyInfo(
                acc.Name,
                HasRegular: acc.HasRegular || (!acc.HasBold && !acc.HasItalic && !acc.HasBoldItalic),
                HasBold: acc.HasBold,
                HasItalic: acc.HasItalic,
                HasBoldItalic: acc.HasBoldItalic,
                IsFixedPitch: acc.IsFixedPitch,
                IsVector: true,
                IsVertical: acc.Name.StartsWith('@'),
                IsSymbol: acc.Name.Contains("Symbol", StringComparison.OrdinalIgnoreCase));
        }

        return Array.AsReadOnly(result);
    }

    private static bool TryRegisterOpenTypeFile(SortedDictionary<string, FontFamilyAccumulator> map, string filePath)
    {
        try
        {
            using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 12)
            {
                return false;
            }

            Span<byte> header = stackalloc byte[12];
            if (!TryReadExact(stream, header))
            {
                return false;
            }

            uint sfntTag = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (sfntTag == 0x74746366u) // 'ttcf' TrueType Collection
            {
                uint numFonts = BinaryPrimitives.ReadUInt32BigEndian(header.Slice(8, 4));
                int count = (int)Math.Min(numFonts, 64u);
                if (count <= 0)
                {
                    return false;
                }

                uint[] offsets = new uint[count];
                Span<byte> offsetBytes = stackalloc byte[4];
                for (int i = 0; i < count; i++)
                {
                    if (!TryReadExact(stream, offsetBytes))
                    {
                        break;
                    }

                    offsets[i] = BinaryPrimitives.ReadUInt32BigEndian(offsetBytes);
                }

                bool any = false;
                for (int i = 0; i < count; i++)
                {
                    if (offsets[i] > 0 && TryReadSfntFace(stream, offsets[i], map))
                    {
                        any = true;
                    }
                }

                return any;
            }

            // Standard TrueType (0x00010000 / 'true') or CFF OpenType ('OTTO')
            if (sfntTag is 0x00010000u or 0x74727565u or 0x4F54544Fu)
            {
                return TryReadSfntFace(stream, 0, map);
            }

            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryReadSfntFace(
        FileStream stream,
        long faceOffset,
        SortedDictionary<string, FontFamilyAccumulator> map)
    {
        if (faceOffset < 0 || faceOffset + 12 > stream.Length)
        {
            return false;
        }

        stream.Position = faceOffset;
        Span<byte> sfntHeader = stackalloc byte[12];
        if (!TryReadExact(stream, sfntHeader))
        {
            return false;
        }

        int numTables = BinaryPrimitives.ReadUInt16BigEndian(sfntHeader.Slice(4, 2));
        if (numTables <= 0 || numTables > 256 || faceOffset + 12 + (numTables * 16L) > stream.Length)
        {
            return false;
        }

        uint nameOffset = 0, nameLength = 0;
        uint os2Offset = 0, os2Length = 0;
        uint postOffset = 0, postLength = 0;
        uint headOffset = 0, headLength = 0;

        Span<byte> record = stackalloc byte[16];
        for (int i = 0; i < numTables; i++)
        {
            if (!TryReadExact(stream, record))
            {
                return false;
            }

            uint tag = BinaryPrimitives.ReadUInt32BigEndian(record);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(record.Slice(8, 4));
            uint length = BinaryPrimitives.ReadUInt32BigEndian(record.Slice(12, 4));
            if (offset + (long)length > stream.Length)
            {
                continue;
            }

            switch (tag)
            {
                case 0x6E616D65u: // 'name'
                    nameOffset = offset;
                    nameLength = length;
                    break;
                case 0x4F532F32u: // 'OS/2'
                    os2Offset = offset;
                    os2Length = length;
                    break;
                case 0x706F7374u: // 'post'
                    postOffset = offset;
                    postLength = length;
                    break;
                case 0x68656164u: // 'head'
                    headOffset = offset;
                    headLength = length;
                    break;
            }
        }

        if (nameOffset == 0 || nameLength < 6 || nameLength > 4 * 1024 * 1024)
        {
            return false;
        }

        string? preferredFamily = null;
        string? legacyFamily = null;
        string? subfamily = null;
        ReadNameTable(stream, nameOffset, (int)nameLength, out preferredFamily, out legacyFamily, out subfamily);

        string? family = !string.IsNullOrWhiteSpace(preferredFamily) ? preferredFamily : legacyFamily;
        if (string.IsNullOrWhiteSpace(family))
        {
            return false;
        }

        family = family.Trim();
        bool isBold = false;
        bool isItalic = false;
        bool isFixedPitch = false;

        if (os2Offset > 0 && os2Length >= 64)
        {
            stream.Position = os2Offset;
            Span<byte> os2 = stackalloc byte[64];
            if (TryReadExact(stream, os2))
            {
                ushort weightClass = BinaryPrimitives.ReadUInt16BigEndian(os2.Slice(4, 2));
                ushort fsSelection = BinaryPrimitives.ReadUInt16BigEndian(os2.Slice(62, 2));
                // panose[3] (offset 32 + 3 = 35) == 9 indicates monospaced proportion
                byte panoseProportion = os2[35];
                isBold = weightClass >= 600 || (fsSelection & 0x0020) != 0;
                isItalic = (fsSelection & 0x0001) != 0 || (fsSelection & 0x0200) != 0;
                if (panoseProportion == 9)
                {
                    isFixedPitch = true;
                }
            }
        }

        if (!isBold && !isItalic && headOffset > 0 && headLength >= 46)
        {
            stream.Position = headOffset + 44;
            Span<byte> macStyleBytes = stackalloc byte[2];
            if (TryReadExact(stream, macStyleBytes))
            {
                ushort macStyle = BinaryPrimitives.ReadUInt16BigEndian(macStyleBytes);
                isBold |= (macStyle & 0x01) != 0;
                isItalic |= (macStyle & 0x02) != 0;
            }
        }

        if (!string.IsNullOrWhiteSpace(subfamily))
        {
            isBold |= subfamily.Contains("Bold", StringComparison.OrdinalIgnoreCase);
            isItalic |= subfamily.Contains("Italic", StringComparison.OrdinalIgnoreCase)
                || subfamily.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
        }

        if (!isFixedPitch && postOffset > 0 && postLength >= 16)
        {
            stream.Position = postOffset + 12;
            Span<byte> fixedBytes = stackalloc byte[4];
            if (TryReadExact(stream, fixedBytes))
            {
                isFixedPitch = BinaryPrimitives.ReadUInt32BigEndian(fixedBytes) != 0;
            }
        }

        isFixedPitch |= family.Contains("Mono", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Courier", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Consolas", StringComparison.OrdinalIgnoreCase);

        if (!map.TryGetValue(family, out FontFamilyAccumulator? acc))
        {
            acc = new FontFamilyAccumulator(family) { IsFixedPitch = isFixedPitch };
            map[family] = acc;
        }
        else if (isFixedPitch)
        {
            acc.IsFixedPitch = true;
        }

        if (isBold && isItalic)
        {
            acc.HasBoldItalic = true;
        }
        else if (isBold)
        {
            acc.HasBold = true;
        }
        else if (isItalic)
        {
            acc.HasItalic = true;
        }
        else
        {
            acc.HasRegular = true;
        }

        return true;
    }

    private static void ReadNameTable(
        FileStream stream,
        uint nameOffset,
        int nameLength,
        out string? preferredFamily,
        out string? legacyFamily,
        out string? subfamily)
    {
        preferredFamily = null;
        legacyFamily = null;
        subfamily = null;

        byte[] table = new byte[nameLength];
        stream.Position = nameOffset;
        if (!TryReadExact(stream, table))
        {
            return;
        }

        int count = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(2, 2));
        int stringOffset = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(4, 2));
        if (stringOffset >= table.Length)
        {
            return;
        }

        int preferredScore = -1;
        int legacyScore = -1;
        int subfamilyScore = -1;

        for (int i = 0; i < count; i++)
        {
            int recOffset = 6 + (i * 12);
            if (recOffset + 12 > table.Length)
            {
                break;
            }

            ushort platformId = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(recOffset, 2));
            ushort encodingId = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(recOffset + 2, 2));
            ushort languageId = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(recOffset + 4, 2));
            ushort nameId = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(recOffset + 6, 2));
            ushort length = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(recOffset + 8, 2));
            ushort offset = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(recOffset + 10, 2));

            if (nameId is not (1 or 2 or 16 or 17))
            {
                continue;
            }

            int start = stringOffset + offset;
            if (length == 0 || start < 0 || start + length > table.Length)
            {
                continue;
            }

            string? decoded = DecodeNameString(table.AsSpan(start, length), platformId, encodingId);
            if (string.IsNullOrWhiteSpace(decoded))
            {
                continue;
            }

            int score = ScoreNameRecord(platformId, languageId);
            switch (nameId)
            {
                case 16:
                    if (score > preferredScore)
                    {
                        preferredScore = score;
                        preferredFamily = decoded;
                    }

                    break;
                case 1:
                    if (score > legacyScore)
                    {
                        legacyScore = score;
                        legacyFamily = decoded;
                    }

                    break;
                case 17:
                case 2:
                    if (score > subfamilyScore || (nameId == 17 && score >= subfamilyScore))
                    {
                        subfamilyScore = score;
                        subfamily = decoded;
                    }

                    break;
            }
        }
    }

    private static int ScoreNameRecord(ushort platformId, ushort languageId)
    {
        // Prefer Windows Unicode US English, then Unicode, then Mac Roman English.
        if (platformId == 3 && languageId == 0x0409)
        {
            return 4;
        }

        if (platformId == 3)
        {
            return 3;
        }

        if (platformId == 0)
        {
            return 2;
        }

        if (platformId == 1 && languageId == 0)
        {
            return 1;
        }

        return 0;
    }

    private static string? DecodeNameString(ReadOnlySpan<byte> bytes, ushort platformId, ushort encodingId)
    {
        if (platformId is 3 or 0)
        {
            if ((bytes.Length & 1) != 0)
            {
                return null;
            }

            return Encoding.BigEndianUnicode.GetString(bytes);
        }

        if (platformId == 1 && encodingId == 0)
        {
            return Encoding.Latin1.GetString(bytes);
        }

        return null;
    }

    private static bool TryReadExact(Stream stream, Span<byte> destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int read = stream.Read(destination[total..]);
            if (read <= 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    private static void RegisterFontFile(SortedDictionary<string, FontFamilyAccumulator> map, string rawStem)
    {
        if (string.IsNullOrWhiteSpace(rawStem))
        {
            return;
        }

        bool isBold = rawStem.Contains("Bold", StringComparison.OrdinalIgnoreCase);
        bool isItalic = rawStem.Contains("Italic", StringComparison.OrdinalIgnoreCase)
            || rawStem.Contains("Oblique", StringComparison.OrdinalIgnoreCase);

        string family = rawStem;
        int dashIndex = family.IndexOf('-');
        if (dashIndex > 0)
        {
            family = family[..dashIndex];
        }

        family = family.Replace('_', ' ').Trim();
        if (family.Length == 0)
        {
            return;
        }

        if (!map.TryGetValue(family, out FontFamilyAccumulator? acc))
        {
            acc = new FontFamilyAccumulator(family)
            {
                IsFixedPitch = family.Contains("Mono", StringComparison.OrdinalIgnoreCase)
                    || family.Contains("Courier", StringComparison.OrdinalIgnoreCase)
                    || family.Contains("Consolas", StringComparison.OrdinalIgnoreCase),
            };
            map[family] = acc;
        }

        if (isBold && isItalic)
        {
            acc.HasBoldItalic = true;
        }
        else if (isBold)
        {
            acc.HasBold = true;
        }
        else if (isItalic)
        {
            acc.HasItalic = true;
        }
        else
        {
            acc.HasRegular = true;
        }
    }

    private static IEnumerable<string> GetSystemFontDirectories()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            yield break;
        }

        if (OperatingSystem.IsBrowser())
        {
            yield break;
        }

        if (OperatingSystem.IsAndroid())
        {
            yield return "/system/fonts";
            yield return "/product/fonts";
            yield return "/vendor/fonts";
            yield break;
        }

        if (OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
        {
            yield return "/System/Library/Fonts";
            yield return "/System/Library/Fonts/Core";
            yield return "/System/Library/Fonts/CoreAddition";
            yield break;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return "/System/Library/Fonts";
            yield return "/Library/Fonts";
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                yield return Path.Combine(home, "Library", "Fonts");
            }

            yield break;
        }

        yield return "/usr/share/fonts";
        yield return "/usr/local/share/fonts";
        string linuxHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(linuxHome))
        {
            yield return Path.Combine(linuxHome, ".local", "share", "fonts");
            yield return Path.Combine(linuxHome, ".fonts");
        }
    }

    private sealed class FontFamilyAccumulator(string name)
    {
        public string Name { get; } = name;

        public bool HasRegular { get; set; }

        public bool HasBold { get; set; }

        public bool HasItalic { get; set; }

        public bool HasBoldItalic { get; set; }

        public bool IsFixedPitch { get; set; }
    }
}
