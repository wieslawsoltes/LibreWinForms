// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.ObjectModel;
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

                    RegisterFontFile(found, Path.GetFileNameWithoutExtension(file));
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
