using System.Buffers.Binary;
using GrimPlanner.Core.Cache;

namespace GrimPlanner.Core.Tests;

public sealed class ImageHeaderTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static byte[] Png(int width, int height)
    {
        var bytes = new byte[64];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }

    private static byte[] Sof(int width, int height) => new byte[]
    {
        // SOF0, length 17: precision, height, width, 3 components x 3 bytes
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03,
        0, 0, 0, 0, 0, 0, 0, 0, 0,
    };

    private static readonly byte[] JpegStart = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x06, (byte)'J', (byte)'F', (byte)'I', (byte)'F' };
    private static readonly byte[] JpegEnd = { 0xFF, 0xD9 };

    // SOI, an APP0 segment to skip, a frame header, end of image
    private static byte[] Jpeg(int width, int height) => JpegStart.Concat(Sof(width, height)).Concat(JpegEnd).ToArray();

    [Fact]
    public void Reads_png_and_jpeg_sizes()
    {
        Assert.True(ImageHeader.TryReadSize(new MemoryStream(Png(640, 480)), out var w, out var h));
        Assert.Equal((640, 480), (w, h));
        Assert.True(ImageHeader.TryReadSize(new MemoryStream(Jpeg(1920, 1080)), out w, out h));
        Assert.Equal((1920, 1080), (w, h));
    }

    [Fact]
    public void Small_file_claiming_a_huge_size_is_refused_before_decoding()
    {
        var bomb = _folder.File("bomb.png", Png(60_000, 60_000));
        var normal = _folder.File("render.png", Png(2000, 1500));

        Assert.False(ImageHeader.IsSafeToDecode(bomb));
        Assert.True(ImageHeader.IsSafeToDecode(normal));
    }

    private static byte[] Bmp(int width, int height)
    {
        var bytes = new byte[64];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22), height);
        return bytes;
    }

    private static byte[] WebP(string chunk)
    {
        var bytes = new byte[64];
        System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        System.Text.Encoding.ASCII.GetBytes("WEBP").CopyTo(bytes, 8);
        System.Text.Encoding.ASCII.GetBytes(chunk).CopyTo(bytes, 12);
        return bytes;
    }

    [Theory]
    [InlineData(800, 600, 800, 600)]
    [InlineData(800, -600, 800, 600)]
    public void Reads_bmp_sizes_including_top_down_bitmaps(int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.True(ImageHeader.TryReadSize(new MemoryStream(Bmp(width, height)), out var w, out var h));
        Assert.Equal((expectedWidth, expectedHeight), (w, h));
    }

    [Fact]
    public void Bmp_with_minimum_int_height_is_refused_without_throwing()
    {
        var crafted = _folder.File("crafted.bmp", Bmp(100, int.MinValue));

        Assert.False(ImageHeader.TryReadSize(new MemoryStream(Bmp(100, int.MinValue)), out _, out _));
        Assert.False(ImageHeader.IsSafeToDecode(crafted));
    }

    [Fact]
    public void Reads_all_three_webp_variants()
    {
        var extended = WebP("VP8X");
        extended[24] = 0x7F; extended[25] = 0x02; // width - 1 = 639
        extended[27] = 0xDF; extended[28] = 0x01; // height - 1 = 479
        Assert.True(ImageHeader.TryReadSize(new MemoryStream(extended), out var w, out var h));
        Assert.Equal((640, 480), (w, h));

        var lossless = WebP("VP8L");
        BinaryPrimitives.WriteUInt32LittleEndian(lossless.AsSpan(21), (uint)(639 | 479 << 14));
        Assert.True(ImageHeader.TryReadSize(new MemoryStream(lossless), out w, out h));
        Assert.Equal((640, 480), (w, h));

        var lossy = WebP("VP8 ");
        BinaryPrimitives.WriteUInt16LittleEndian(lossy.AsSpan(26), 640);
        BinaryPrimitives.WriteUInt16LittleEndian(lossy.AsSpan(28), 480);
        Assert.True(ImageHeader.TryReadSize(new MemoryStream(lossy), out w, out h));
        Assert.Equal((640, 480), (w, h));
    }

    [Fact]
    public void Riff_that_is_not_webp_and_broken_jpegs_are_refused()
    {
        var wave = WebP("VP8X");
        System.Text.Encoding.ASCII.GetBytes("WAVE").CopyTo(wave, 8);
        // SOI, a 16-byte APP0, then a frame header cut off before its size fields
        var truncatedJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 }.Concat(new byte[14]).Concat(new byte[] { 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00 }).ToArray();
        var zeroSizeFrame = Jpeg(0, 0);
        var zeroLengthSegment = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x00 }.Concat(new byte[40]).ToArray();

        Assert.False(ImageHeader.TryReadSize(new MemoryStream(wave), out _, out _));
        Assert.False(ImageHeader.TryReadSize(new MemoryStream(truncatedJpeg), out _, out _));
        Assert.False(ImageHeader.TryReadSize(new MemoryStream(zeroSizeFrame), out _, out _));
        Assert.False(ImageHeader.TryReadSize(new MemoryStream(zeroLengthSegment), out _, out _));
    }

    [Fact]
    public void Jpeg_frame_hidden_after_junk_bytes_is_refused()
    {
        // a decoder that resyncs could find a different frame than a lenient scanner
        var crafted = JpegStart.Concat(new byte[] { 0x12, 0x34 }).Concat(Sof(100, 100)).Concat(JpegEnd).ToArray();

        Assert.False(ImageHeader.TryReadSize(new MemoryStream(crafted), out _, out _));
    }

    [Fact]
    public void Largest_of_several_jpeg_frames_counts()
    {
        var twoFrames = JpegStart.Concat(Sof(100, 100)).Concat(Sof(20_000, 20_000)).Concat(JpegEnd).ToArray();
        var path = _folder.File("two-frames.jpg", twoFrames);

        Assert.True(ImageHeader.TryRead(new MemoryStream(twoFrames), out var format, out var w, out var h));
        Assert.Equal((ImageFormat.Jpeg, 20_000, 20_000), (format, w, h));
        Assert.False(ImageHeader.IsSafeToDecode(path));
    }

    [Fact]
    public void Jpeg_that_never_reaches_the_image_data_is_refused()
    {
        var app = new byte[] { 0xFF, 0xE1, 0x00, 0x02 }; // empty APP1 segment
        var endless = JpegStart.Concat(Sof(100, 100)).Concat(Enumerable.Repeat(app, 1100).SelectMany(a => a)).ToArray();

        Assert.False(ImageHeader.TryReadSize(new MemoryStream(endless), out _, out _));
    }

    [Fact]
    public void Read_if_safe_returns_the_checked_bytes_or_nothing()
    {
        var good = _folder.File("good.png", Png(300, 200));
        var bomb = _folder.File("bomb.png", Png(60_000, 60_000));

        Assert.Equal(Png(300, 200), ImageHeader.ReadIfSafe(good, out var format));
        Assert.Equal(ImageFormat.Png, format);
        Assert.Null(ImageHeader.ReadIfSafe(bomb, out _));
    }

    [Fact]
    public void Reports_the_detected_format_whatever_the_extension()
    {
        var pngNamedJpg = _folder.File("render.jpg", Png(300, 200));

        Assert.True(ImageHeader.IsSafeToDecode(pngNamedJpg, out var format));
        Assert.Equal(ImageFormat.Png, format);
    }

    [Fact]
    public void Unknown_format_and_oversized_files_are_refused()
    {
        var unknown = _folder.File("notes.png", new byte[64]);
        var big = _folder.File("big.png", Png(100, 100));

        Assert.False(ImageHeader.IsSafeToDecode(unknown));
        Assert.False(ImageHeader.IsSafeToDecode(big, maxFileBytes: 10));
    }
}
