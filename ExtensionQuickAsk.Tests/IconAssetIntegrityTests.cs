using System.Text.RegularExpressions;
using System.Xml.Linq;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class IconAssetIntegrityTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ExtensionQuickAsk.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate ExtensionQuickAsk.sln from test base directory.");
    }

    [Fact]
    public void IconCatalog_AllReferencedSvgAssetsExist_AndNoOrphanSvgsRemain()
    {
        var root = FindRepoRoot();
        var appDir = Path.Combine(root, "ExtensionQuickAsk");
        var iconCatalogPath = Path.Combine(appDir, "Services", "IconCatalog.cs");
        var iconsDir = Path.Combine(appDir, "Assets", "Icons");

        Assert.True(File.Exists(iconCatalogPath), $"Missing {iconCatalogPath}");
        var source = File.ReadAllText(iconCatalogPath);

        var matches = Regex.Matches(source, @"@""(Assets\\Icons\\[^""]+\.svg)""");
        Assert.NotEmpty(matches);

        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in matches)
        {
            var rel = m.Groups[1].Value;
            referenced.Add(rel);
            var fullPath = Path.Combine(appDir, rel);
            Assert.True(File.Exists(fullPath), $"IconCatalog references missing SVG asset: {rel}");
        }

        // Verify no orphan SVG files remain under Assets\Icons
        var onDisk = Directory.EnumerateFiles(iconsDir, "*.svg", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(appDir, f))
            .ToList();

        var orphans = onDisk.Where(rel => !referenced.Contains(rel)).ToList();
        Assert.Empty(orphans);

        // Verify MSIX & README backward-compatible app brand SVG paths exist
        Assert.True(File.Exists(Path.Combine(iconsDir, "ai-chat-dark.svg")));
        Assert.True(File.Exists(Path.Combine(iconsDir, "ai-chat-light.svg")));
    }

    [Fact]
    public void IconCatalog_ContainsNoMonochromeSegoeFontGlyphs()
    {
        var root = FindRepoRoot();
        var iconCatalogPath = Path.Combine(root, "ExtensionQuickAsk", "Services", "IconCatalog.cs");
        var source = File.ReadAllText(iconCatalogPath);

        Assert.DoesNotMatch(@"new\s*(?:IconInfo)?\s*\(\s*""\\u[EeFf][0-9A-Fa-f]{3}""", source);
    }

    [Fact]
    public void IconCatalog_HandlesEveryBrandAndSearchEngineEnumKey()
    {
        var root = FindRepoRoot();
        var iconCatalogPath = Path.Combine(root, "ExtensionQuickAsk", "Services", "IconCatalog.cs");
        var source = File.ReadAllText(iconCatalogPath);

        foreach (var key in Enum.GetValues<BrandIconKey>())
        {
            if (key == BrandIconKey.AppBrand)
            {
                continue;
            }

            Assert.Contains($"BrandIconKey.{key}", source, StringComparison.Ordinal);
        }

        foreach (var key in Enum.GetValues<SearchEngineIconKey>())
        {
            if (key == SearchEngineIconKey.Auto)
            {
                continue;
            }

            Assert.Contains($"SearchEngineIconKey.{key}", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AllSvgAssets_AreValidXml_AndDirect2DSvgImageSourceSafe()
    {
        var root = FindRepoRoot();
        var iconsDir = Path.Combine(root, "ExtensionQuickAsk", "Assets", "Icons");
        var svgFiles = Directory.EnumerateFiles(iconsDir, "*.svg", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(svgFiles);

        var forbiddenTokens = new[] { "<filter", "<mask", "<text", "<style", "currentColor", "width=\"1em\"", "height=\"1em\"", "style=\"flex:" };

        foreach (var file in svgFiles)
        {
            var rel = Path.GetRelativePath(iconsDir, file);
            var text = File.ReadAllText(file);

            foreach (var token in forbiddenTokens)
            {
                Assert.False(
                    text.Contains(token, StringComparison.OrdinalIgnoreCase),
                    $"SVG '{rel}' contains Direct2D-incompatible token '{token}'.");
            }

            var doc = XDocument.Parse(text);
            Assert.NotNull(doc.Root);
            Assert.Equal("svg", doc.Root!.Name.LocalName);

            var widthAttr = doc.Root.Attribute("width")?.Value;
            var heightAttr = doc.Root.Attribute("height")?.Value;
            var viewBoxAttr = doc.Root.Attribute("viewBox")?.Value;

            Assert.True(double.TryParse(widthAttr, out var w) && w > 0, $"SVG '{rel}' must have numeric positive width (got '{widthAttr}').");
            Assert.True(double.TryParse(heightAttr, out var h) && h > 0, $"SVG '{rel}' must have numeric positive height (got '{heightAttr}').");
            Assert.False(string.IsNullOrWhiteSpace(viewBoxAttr), $"SVG '{rel}' must specify a viewBox.");
        }
    }

    [Fact]
    public void BrandIconAssetPaths_MapsEveryBrandKeyToExistingLightAndDarkSvg()
    {
        var root = FindRepoRoot();
        var appDir = Path.Combine(root, "ExtensionQuickAsk");

        foreach (var key in Enum.GetValues<BrandIconKey>())
        {
            foreach (var isDark in new[] { false, true })
            {
                var rel = BrandIconAssetPaths.GetRelativeSvgPath(key, isDark);
                Assert.False(string.IsNullOrWhiteSpace(rel));
                var fullPath = Path.Combine(appDir, rel);
                Assert.True(File.Exists(fullPath), $"Missing brand SVG for {key} (isDark={isDark}): {rel}");
            }
        }
    }
}
