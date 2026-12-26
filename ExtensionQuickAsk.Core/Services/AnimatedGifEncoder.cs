using System.Buffers.Binary;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Zero-dependency, NativeAOT-safe GIF89a animated image encoder with a 256-color Global Color Table,
/// infinite <c>NETSCAPE2.0</c> looping, transparency, cropped frame sub-rectangles, and standard
/// variable-width LZW compression.
/// </summary>
internal sealed class AnimatedGifEncoder : IDisposable
{
    private const int MinCodeSize = 8;
    private const int ClearCode = 1 << MinCodeSize; // 256
    private const int EoiCode = ClearCode + 1;      // 257
    private const int FirstEntryCode = ClearCode + 2; // 258
    private const int MaxTableCodes = 4096;
    private const int HashTableSize = 8192;
    private const int HashTableMask = HashTableSize - 1;

    private readonly MemoryStream _stream;
    private readonly int _canvasWidth;
    private readonly int _canvasHeight;
    private readonly byte _transparentIndex;

    // Reusable open-addressed LZW hash table across frames (zero per-frame allocations)
    private readonly int[] _hashKeys = new int[HashTableSize];
    private readonly short[] _hashValues = new short[HashTableSize];
    private readonly byte[] _subBlockBuffer = new byte[255];

    public AnimatedGifEncoder(
        int canvasWidth,
        int canvasHeight,
        ReadOnlySpan<byte> rgbPalette256,
        byte transparentIndex = 0,
        ushort loopCount = 0,
        bool enableLoop = true)
    {
        if (canvasWidth <= 0 || canvasWidth > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(canvasWidth));
        }

        if (canvasHeight <= 0 || canvasHeight > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(canvasHeight));
        }

        if (rgbPalette256.Length != 256 * 3)
        {
            throw new ArgumentException("Global Color Table must contain exactly 256 RGB entries (768 bytes).", nameof(rgbPalette256));
        }

        _canvasWidth = canvasWidth;
        _canvasHeight = canvasHeight;
        _transparentIndex = transparentIndex;
        _stream = new MemoryStream(64 * 1024);

        WriteHeader(rgbPalette256, loopCount, enableLoop);
    }

    public void AddFrame(
        int left,
        int top,
        int width,
        int height,
        ReadOnlySpan<byte> indexedPixels,
        ushort delayCentiseconds)
    {
        if (left < 0 || top < 0 || width <= 0 || height <= 0 ||
            left + width > _canvasWidth || top + height > _canvasHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Frame sub-rectangle exceeds canvas bounds.");
        }

        if (indexedPixels.Length != width * height)
        {
            throw new ArgumentException("Indexed pixel buffer length must equal width * height.", nameof(indexedPixels));
        }

        // Graphic Control Extension (8 bytes): disposal=2 (Restore to Background), transparent=1
        Span<byte> gce = stackalloc byte[8];
        gce[0] = 0x21;
        gce[1] = 0xF9;
        gce[2] = 0x04;
        gce[3] = 0x09; // (2 << 2) | 1
        BinaryPrimitives.WriteUInt16LittleEndian(gce[4..6], delayCentiseconds);
        gce[6] = _transparentIndex;
        gce[7] = 0x00;
        _stream.Write(gce);

        // Image Descriptor (10 bytes)
        Span<byte> desc = stackalloc byte[10];
        desc[0] = 0x2C;
        BinaryPrimitives.WriteUInt16LittleEndian(desc[1..3], (ushort)left);
        BinaryPrimitives.WriteUInt16LittleEndian(desc[3..5], (ushort)top);
        BinaryPrimitives.WriteUInt16LittleEndian(desc[5..7], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(desc[7..9], (ushort)height);
        desc[9] = 0x00; // No local color table, non-interlaced
        _stream.Write(desc);

        // LZW Minimum Code Size + compressed sub-blocks
        _stream.WriteByte(MinCodeSize);
        WriteLzwCompressedPixels(indexedPixels);
        _stream.WriteByte(0x00); // Sub-block terminator
    }

    public byte[] Finish()
    {
        _stream.WriteByte(0x3B); // GIF Trailer
        return _stream.ToArray();
    }

    public void Dispose() => _stream.Dispose();

    private void WriteHeader(ReadOnlySpan<byte> rgbPalette256, ushort loopCount, bool enableLoop)
    {
        // "GIF89a"
        _stream.Write("GIF89a"u8);

        // Logical Screen Descriptor (7 bytes)
        Span<byte> lsd = stackalloc byte[7];
        BinaryPrimitives.WriteUInt16LittleEndian(lsd[0..2], (ushort)_canvasWidth);
        BinaryPrimitives.WriteUInt16LittleEndian(lsd[2..4], (ushort)_canvasHeight);
        lsd[4] = 0xF7; // GCT present (1), 8-bit color res (7), unsorted (0), 256 entries (7)
        lsd[5] = _transparentIndex;
        lsd[6] = 0x00;
        _stream.Write(lsd);

        // Global Color Table (768 bytes)
        _stream.Write(rgbPalette256);

        if (!enableLoop)
        {
            // Omitting NETSCAPE2.0 causes GIF89a decoders (including Windows WIC / WinUI 3 BitmapImage)
            // to play frames 0..N-1 exactly once and hold cleanly on the final frame.
            return;
        }

        // NETSCAPE2.0 Application Extension (19 bytes) for looping playback
        Span<byte> netscape = stackalloc byte[19];
        netscape[0] = 0x21;
        netscape[1] = 0xFF;
        netscape[2] = 0x0B;
        "NETSCAPE2.0"u8.CopyTo(netscape[3..14]);
        netscape[14] = 0x03;
        netscape[15] = 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(netscape[16..18], loopCount);
        netscape[18] = 0x00;
        _stream.Write(netscape);
    }

    private void WriteLzwCompressedPixels(ReadOnlySpan<byte> pixels)
    {
        Array.Fill(_hashKeys, -1);

        var codeSize = MinCodeSize + 1; // 9 bits initially
        var nextCode = FirstEntryCode;  // 258
        var bitBuffer = 0;
        var bitCount = 0;
        var subBlockLen = 0;

        void FlushSubBlock()
        {
            if (subBlockLen > 0)
            {
                _stream.WriteByte((byte)subBlockLen);
                _stream.Write(_subBlockBuffer, 0, subBlockLen);
                subBlockLen = 0;
            }
        }

        void EmitCode(int code, int bits)
        {
            bitBuffer |= code << bitCount;
            bitCount += bits;
            while (bitCount >= 8)
            {
                _subBlockBuffer[subBlockLen++] = (byte)(bitBuffer & 0xFF);
                if (subBlockLen == 255)
                {
                    FlushSubBlock();
                }

                bitBuffer >>= 8;
                bitCount -= 8;
            }
        }

        EmitCode(ClearCode, codeSize);

        var prefix = (int)pixels[0];
        for (var i = 1; i < pixels.Length; i++)
        {
            var k = pixels[i];
            var key = (prefix << 8) | k;
            var slot = ((prefix << 5) ^ k ^ (prefix >> 3)) & HashTableMask;

            var found = false;
            while (true)
            {
                var existingKey = _hashKeys[slot];
                if (existingKey == key)
                {
                    prefix = _hashValues[slot];
                    found = true;
                    break;
                }

                if (existingKey == -1)
                {
                    break;
                }

                slot = (slot + 1) & HashTableMask;
            }

            if (found)
            {
                continue;
            }

            EmitCode(prefix, codeSize);

            if (nextCode == (1 << codeSize) && codeSize < 12)
            {
                codeSize++;
            }

            if (nextCode < MaxTableCodes)
            {
                _hashKeys[slot] = key;
                _hashValues[slot] = (short)nextCode;
                nextCode++;
            }
            else
            {
                EmitCode(ClearCode, codeSize);
                Array.Fill(_hashKeys, -1);
                codeSize = MinCodeSize + 1;
                nextCode = FirstEntryCode;
            }

            prefix = k;
        }

        EmitCode(prefix, codeSize);
        if (nextCode == (1 << codeSize) && codeSize < 12)
        {
            codeSize++;
        }

        EmitCode(EoiCode, codeSize);

        if (bitCount > 0)
        {
            _subBlockBuffer[subBlockLen++] = (byte)(bitBuffer & 0xFF);
        }

        FlushSubBlock();
    }
}
