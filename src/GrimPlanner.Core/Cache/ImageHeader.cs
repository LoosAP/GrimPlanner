using System.Buffers.Binary;

namespace GrimPlanner.Core.Cache;

/// <summary>
/// Reads picture dimensions from the file header without decoding the picture, so a small file
/// that claims a huge size (a decompression bomb in a downloaded model folder) can be refused
/// before it is decoded. Supports PNG, JPEG, WebP and BMP.
/// </summary>
public static class ImageHeader
{
    public const long DefaultMaxPixels = 32L * 1024 * 1024;
    public const long DefaultMaxFileBytes = 32L * 1024 * 1024;

    /// <summary>True when the picture is small enough on disk and in pixels to decode safely.</summary>
    public static bool IsSafeToDecode(string path, long maxPixels = DefaultMaxPixels, long maxFileBytes = DefaultMaxFileBytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > maxFileBytes)
            {
                return false;
            }
            using var stream = info.OpenRead();
            return TryReadSize(stream, out var width, out var height)
                   && width > 0 && height > 0 && (long)width * height <= maxPixels;
        }
        catch (Exception)
        {
            return false; // fail closed: a header we cannot read is not decoded
        }
    }

    public static bool TryReadSize(Stream stream, out int width, out int height)
    {
        width = height = 0;
        var head = new byte[32];
        var read = stream.Read(head, 0, head.Length);
        if (read < 24)
        {
            return false;
        }

        // PNG: signature, then the IHDR chunk with big-endian width and height
        if (head[0] == 0x89 && head[1] == (byte)'P' && head[2] == (byte)'N' && head[3] == (byte)'G')
        {
            width = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(16));
            height = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(20));
            return true;
        }

        // BMP: "BM", then a header with little-endian width and (signed) height
        if (head[0] == (byte)'B' && head[1] == (byte)'M' && read >= 26)
        {
            width = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(18));
            var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(22));
            if (rawHeight == int.MinValue)
            {
                return false; // Math.Abs would overflow; no real bitmap is this tall
            }
            height = Math.Abs(rawHeight); // negative means top-down rows
            return true;
        }

        // WebP: RIFF....WEBP, then a VP8 / VP8L / VP8X chunk
        if (head[0] == (byte)'R' && head[1] == (byte)'I' && head[8] == (byte)'W' && head[9] == (byte)'E' && read >= 30)
        {
            var chunk = System.Text.Encoding.ASCII.GetString(head, 12, 4);
            switch (chunk)
            {
                case "VP8X":
                    width = 1 + (head[24] | head[25] << 8 | head[26] << 16);
                    height = 1 + (head[27] | head[28] << 8 | head[29] << 16);
                    return true;
                case "VP8L":
                    var bits = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(21));
                    width = 1 + (int)(bits & 0x3FFF);
                    height = 1 + (int)((bits >> 14) & 0x3FFF);
                    return true;
                case "VP8 ":
                    width = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(26)) & 0x3FFF;
                    height = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(28)) & 0x3FFF;
                    return true;
            }
            return false;
        }

        // JPEG: walk the segments until a start-of-frame marker
        if (head[0] == 0xFF && head[1] == 0xD8)
        {
            stream.Position = 2;
            var segment = new byte[7];
            for (var guard = 0; guard < 1000; guard++)
            {
                int marker;
                do
                {
                    marker = stream.ReadByte();
                } while (marker == 0xFF);
                if (marker < 0)
                {
                    return false;
                }
                if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
                {
                    continue; // markers without a length
                }
                if (stream.Read(segment, 0, 2) < 2)
                {
                    return false;
                }
                var length = segment[0] << 8 | segment[1];
                var isFrame = marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;
                if (isFrame)
                {
                    if (stream.Read(segment, 0, 5) < 5)
                    {
                        return false;
                    }
                    height = segment[1] << 8 | segment[2];
                    width = segment[3] << 8 | segment[4];
                    return width > 0 && height > 0;
                }
                if (length < 2)
                {
                    return false;
                }
                stream.Seek(length - 2, SeekOrigin.Current);
            }
        }
        return false;
    }
}
