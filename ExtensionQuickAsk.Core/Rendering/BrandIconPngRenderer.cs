using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using ExtensionQuickAsk.Core.Services;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.System.Com;

namespace ExtensionQuickAsk.Core.Rendering;

/// <summary>
/// Off-screen Direct2D 1.3 (<c>ID2D1DeviceContext5::CreateSvgDocument</c> on WARP) SVG-to-PNG
/// rasterizer and disk cache for official model brand logos. Produces crisp 3x HiDPI transparent
/// <c>file:///</c> PNG URIs so WinUI 3 Adaptive Cards <c>Image</c> elements render every brand logo
/// synchronously and reliably across all Command Palette versions and Light/Dark themes.
/// </summary>
public sealed unsafe class BrandIconPngRenderer
{
    private const string CacheVersion = "v1";
    private const int DefaultLogicalSize = 20;
    private const float DefaultDpiScale = 3.0f;

    private static readonly uint[] CrcTable = BuildCrcTable();

    private readonly string _cacheRoot;
    private readonly string _assetsBaseDirectory;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly ConcurrentDictionary<string, string> _uriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _renderLock = new();

    public BrandIconPngRenderer(
        string cacheDirectory,
        string assetsBaseDirectory,
        Func<bool>? isDarkThemeDetector = null)
    {
        var baseCache = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_BrandIconCache")
            : cacheDirectory;
        _cacheRoot = Path.Combine(baseCache, CacheVersion);
        _assetsBaseDirectory = assetsBaseDirectory ?? string.Empty;
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        Directory.CreateDirectory(_cacheRoot);
    }

    public string? GetOrRenderBrandIconUri(
        BrandIconKey key,
        int logicalSize = DefaultLogicalSize,
        float dpiScale = DefaultDpiScale)
    {
        var isDark = _isDarkThemeDetector();
        var themeTag = isDark ? "dark" : "light";
        var pixelSize = Math.Clamp((int)Math.Round(logicalSize * dpiScale), 16, 256);
        var cacheKey = $"{key.ToString().ToLowerInvariant()}_{themeTag}_{pixelSize}";

        if (_uriCache.TryGetValue(cacheKey, out var cachedUri))
        {
            var localPath = new Uri(cachedUri).LocalPath;
            if (File.Exists(localPath))
            {
                return cachedUri;
            }
        }

        var filePath = Path.Combine(_cacheRoot, $"brand_{cacheKey}.png");
        if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
        {
            lock (_renderLock)
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
                {
                    var relSvgPath = BrandIconAssetPaths.GetRelativeSvgPath(key, isDark);
                    var fullSvgPath = Path.Combine(_assetsBaseDirectory, relSvgPath);
                    if (!File.Exists(fullSvgPath))
                    {
                        return null;
                    }

                    try
                    {
                        var svgBytes = File.ReadAllBytes(fullSvgPath);
                        var pngBytes = RasterizeSvgBytesToPng(svgBytes, pixelSize);
                        if (pngBytes is null || pngBytes.Length < 40)
                        {
                            return null;
                        }

                        Directory.CreateDirectory(_cacheRoot);
                        var tmp = $"{filePath}.{Guid.NewGuid():N}.tmp";
                        File.WriteAllBytes(tmp, pngBytes);
                        File.Move(tmp, filePath, overwrite: true);
                    }
                    catch
                    {
                        return null;
                    }
                }
            }
        }

        var uri = new Uri(filePath, UriKind.Absolute).AbsoluteUri;
        _uriCache[cacheKey] = uri;
        return uri;
    }

    public static byte[]? RasterizeSvgBytesToPng(ReadOnlySpan<byte> svgBytes, int pixelSize)
    {
        if (svgBytes.IsEmpty || pixelSize <= 0)
        {
            return null;
        }

        var size = Math.Clamp(pixelSize, 16, 512);
        var hrCom = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
        if (hrCom.Failed && hrCom.Value != unchecked((int)0x80010106))
        {
            return null;
        }

        ID3D11Device* d3dDevice = null;
        ID3D11DeviceContext* d3dContext = null;
        IDXGIDevice* dxgiDevice = null;
        ID2D1Factory6* d2dFactory = null;
        ID2D1Device5* d2dDevice = null;
        ID2D1DeviceContext5* dc5 = null;
        ID2D1Bitmap1* targetBitmap = null;
        ID2D1Bitmap1* stagingBitmap = null;
        IStream* memStream = null;
        ID2D1SvgDocument* svgDoc = null;
        ID2D1SvgElement* svgRoot = null;

        try
        {
            if (!TryCreateD3DDevice(out d3dDevice, out d3dContext))
            {
                return null;
            }

            var dxgiGuid = typeof(IDXGIDevice).GUID;
            void* rawDxgi = null;
            if (d3dDevice->QueryInterface(&dxgiGuid, &rawDxgi).Failed || rawDxgi is null)
            {
                return null;
            }

            dxgiDevice = (IDXGIDevice*)rawDxgi;

            var factory6Guid = typeof(ID2D1Factory6).GUID;
            if (PInvoke.D2D1CreateFactory(
                D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_MULTI_THREADED,
                in factory6Guid,
                null,
                out var rawFactory).Failed || rawFactory is null)
            {
                return null;
            }

            d2dFactory = (ID2D1Factory6*)rawFactory;
            d2dFactory->CreateDevice(dxgiDevice, &d2dDevice);
            if (d2dDevice is null)
            {
                return null;
            }

            d2dDevice->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS.D2D1_DEVICE_CONTEXT_OPTIONS_NONE, &dc5);
            if (dc5 is null)
            {
                return null;
            }

            var pixelFormat = new D2D1_PIXEL_FORMAT
            {
                format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
                alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED,
            };

            var targetProps = new D2D1_BITMAP_PROPERTIES1
            {
                pixelFormat = pixelFormat,
                dpiX = 96f,
                dpiY = 96f,
                bitmapOptions = D2D1_BITMAP_OPTIONS.D2D1_BITMAP_OPTIONS_TARGET,
            };

            var stagingProps = new D2D1_BITMAP_PROPERTIES1
            {
                pixelFormat = pixelFormat,
                dpiX = 96f,
                dpiY = 96f,
                bitmapOptions = D2D1_BITMAP_OPTIONS.D2D1_BITMAP_OPTIONS_CPU_READ |
                                D2D1_BITMAP_OPTIONS.D2D1_BITMAP_OPTIONS_CANNOT_DRAW,
            };

            var bitmapSize = new D2D_SIZE_U { width = (uint)size, height = (uint)size };
            dc5->CreateBitmap(bitmapSize, null, 0, &targetProps, &targetBitmap);
            dc5->CreateBitmap(bitmapSize, null, 0, &stagingProps, &stagingBitmap);
            if (targetBitmap is null || stagingBitmap is null)
            {
                return null;
            }

            dc5->SetTarget((ID2D1Image*)targetBitmap);
            dc5->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);

            fixed (byte* pSvg = svgBytes)
            {
                memStream = PInvoke.SHCreateMemStream(pSvg, (uint)svgBytes.Length);
            }

            if (memStream is null)
            {
                return null;
            }

            var viewport = new D2D_SIZE_F { width = size, height = size };
            dc5->CreateSvgDocument(memStream, viewport, &svgDoc);
            if (svgDoc is null)
            {
                return null;
            }

            // Force root <svg> width/height to fill the requested pixel viewport cleanly using its viewBox.
            svgDoc->GetRoot(&svgRoot);
            if (svgRoot is not null)
            {
                var length = new D2D1_SVG_LENGTH
                {
                    value = size,
                    units = D2D1_SVG_LENGTH_UNITS.D2D1_SVG_LENGTH_UNITS_NUMBER,
                };
                fixed (char* pWidth = "width")
                fixed (char* pHeight = "height")
                {
                    svgRoot->SetAttributeValue(
                        pWidth,
                        D2D1_SVG_ATTRIBUTE_POD_TYPE.D2D1_SVG_ATTRIBUTE_POD_TYPE_LENGTH,
                        &length,
                        (uint)sizeof(D2D1_SVG_LENGTH));
                    svgRoot->SetAttributeValue(
                        pHeight,
                        D2D1_SVG_ATTRIBUTE_POD_TYPE.D2D1_SVG_ATTRIBUTE_POD_TYPE_LENGTH,
                        &length,
                        (uint)sizeof(D2D1_SVG_LENGTH));
                }
            }

            dc5->BeginDraw();
            var transparent = new D2D1_COLOR_F { r = 0f, g = 0f, b = 0f, a = 0f };
            dc5->Clear(&transparent);
            dc5->DrawSvgDocument(svgDoc);
            dc5->EndDraw();

            stagingBitmap->CopyFromBitmap(null, (ID2D1Bitmap*)targetBitmap, null);
            stagingBitmap->Map(D2D1_MAP_OPTIONS.D2D1_MAP_OPTIONS_READ, out var mapped);
            try
            {
                var rgba = new byte[size * size * 4];
                for (var y = 0; y < size; y++)
                {
                    var srcRow = mapped.bits + (y * (int)mapped.pitch);
                    var dstOffset = y * size * 4;
                    for (var x = 0; x < size; x++)
                    {
                        var b = srcRow[(x * 4) + 0];
                        var g = srcRow[(x * 4) + 1];
                        var r = srcRow[(x * 4) + 2];
                        var a = srcRow[(x * 4) + 3];

                        // Un-premultiply PBGRA -> straight RGBA for crisp PNG transparency
                        if (a == 0)
                        {
                            rgba[dstOffset + (x * 4) + 0] = 0;
                            rgba[dstOffset + (x * 4) + 1] = 0;
                            rgba[dstOffset + (x * 4) + 2] = 0;
                            rgba[dstOffset + (x * 4) + 3] = 0;
                        }
                        else if (a == 255)
                        {
                            rgba[dstOffset + (x * 4) + 0] = r;
                            rgba[dstOffset + (x * 4) + 1] = g;
                            rgba[dstOffset + (x * 4) + 2] = b;
                            rgba[dstOffset + (x * 4) + 3] = 255;
                        }
                        else
                        {
                            rgba[dstOffset + (x * 4) + 0] = (byte)Math.Min(255, ((r * 255) + (a / 2)) / a);
                            rgba[dstOffset + (x * 4) + 1] = (byte)Math.Min(255, ((g * 255) + (a / 2)) / a);
                            rgba[dstOffset + (x * 4) + 2] = (byte)Math.Min(255, ((b * 255) + (a / 2)) / a);
                            rgba[dstOffset + (x * 4) + 3] = a;
                        }
                    }
                }

                return EncodeRgbaPng(rgba, size, size);
            }
            finally
            {
                stagingBitmap->Unmap();
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (svgRoot is not null)
            {
                svgRoot->Release();
            }

            if (svgDoc is not null)
            {
                svgDoc->Release();
            }

            if (memStream is not null)
            {
                memStream->Release();
            }

            if (stagingBitmap is not null)
            {
                stagingBitmap->Release();
            }

            if (targetBitmap is not null)
            {
                targetBitmap->Release();
            }

            if (dc5 is not null)
            {
                dc5->Release();
            }

            if (d2dDevice is not null)
            {
                d2dDevice->Release();
            }

            if (d2dFactory is not null)
            {
                d2dFactory->Release();
            }

            if (dxgiDevice is not null)
            {
                dxgiDevice->Release();
            }

            if (d3dContext is not null)
            {
                d3dContext->Release();
            }

            if (d3dDevice is not null)
            {
                d3dDevice->Release();
            }
        }
    }

    private static bool TryCreateD3DDevice(out ID3D11Device* device, out ID3D11DeviceContext* context)
    {
        device = null;
        context = null;

        var featureLevels = stackalloc D3D_FEATURE_LEVEL[]
        {
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_1,
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0,
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_1,
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_0,
        };

        var flags = D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT;
        ID3D11Device* localDevice = null;
        ID3D11DeviceContext* localContext = null;

        // Prefer WARP for deterministic, zero-GPU-wakeup, headless-safe 60x60 icon rasterization.
        var hr = PInvoke.D3D11CreateDevice(
            null,
            D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP,
            HMODULE.Null,
            flags,
            featureLevels,
            4,
            PInvoke.D3D11_SDK_VERSION,
            &localDevice,
            null,
            &localContext);

        if (hr.Failed || localDevice is null)
        {
            hr = PInvoke.D3D11CreateDevice(
                null,
                D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE,
                HMODULE.Null,
                flags,
                featureLevels,
                4,
                PInvoke.D3D11_SDK_VERSION,
                &localDevice,
                null,
                &localContext);
        }

        if (hr.Failed || localDevice is null)
        {
            if (localContext is not null)
            {
                localContext->Release();
            }

            return false;
        }

        device = localDevice;
        context = localContext;
        return true;
    }

    private static byte[] EncodeRgbaPng(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream(512);
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        WriteBigEndianUInt32(ihdr[0..4], (uint)width);
        WriteBigEndianUInt32(ihdr[4..8], (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WritePngChunk(ms, "IHDR", ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Optimal, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WritePngChunk(ms, "IDAT", idatMs.ToArray());
        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        WriteBigEndianUInt32(lenBytes, (uint)data.Length);
        stream.Write(lenBytes);

        Span<byte> typeBytes = stackalloc byte[4];
        Encoding.ASCII.GetBytes(type, typeBytes);
        stream.Write(typeBytes);
        if (!data.IsEmpty)
        {
            stream.Write(data);
        }

        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        WriteBigEndianUInt32(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            crc = CrcTable[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }

            table[n] = c;
        }

        return table;
    }

    private static void WriteBigEndianUInt32(Span<byte> dst, uint value)
    {
        dst[0] = (byte)((value >> 24) & 0xFF);
        dst[1] = (byte)((value >> 16) & 0xFF);
        dst[2] = (byte)((value >> 8) & 0xFF);
        dst[3] = (byte)(value & 0xFF);
    }
}
