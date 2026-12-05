using Jellyfin.Plugin.FranchiseOrganizer.Services;

namespace Jellyfin.Plugin.FranchiseOrganizer.Storage;

/// <summary>What an inspected image is.</summary>
/// <param name="ContentType">image/jpeg, image/png or image/webp.</param>
/// <param name="Extension">jpg, png or webp (never taken from a client file name).</param>
/// <param name="Width">Pixels.</param>
/// <param name="Height">Pixels.</param>
public sealed record ImageInfo(string ContentType, string Extension, int Width, int Height);

/// <summary>
/// Validates uploaded artwork by its CONTENT, never by its name or declared type. Only still JPEG, PNG and WebP images are accepted. Each format is walked
/// structurally (PNG: every chunk and its CRC, IHDR first, IEND last; JPEG: every marker segment, a frame header, a scan, EOI at the very end; WebP: the RIFF
/// size and every chunk, no animation) and nothing may follow the end of the image, so SVG, scripts, executables, truncated files and files with a payload
/// appended are refused. This does not decode pixels; a file that passes is structurally sound, and is later only ever served with its own fixed image
/// content type (and nosniff), never as anything executable. The plugin never re-encodes or alters what was uploaded.
/// </summary>
public static class ImageInspector
{
    /// <summary>Largest accepted file.</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>Smallest accepted width or height.</summary>
    public const int MinSide = 100;

    /// <summary>Largest accepted width or height.</summary>
    public const int MaxSide = 8192;

    /// <summary>Largest accepted pixel count (a decoder's memory is proportional to it).</summary>
    public const long MaxPixels = 16_000_000; // a viewer's browser decodes the whole image: 16 MP is about 64 MB, plenty for a 4K backdrop

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Checks the bytes and describes the image, or throws <see cref="FranchiseException"/> (Invalid) saying why not.</summary>
    /// <param name="data">The whole file.</param>
    /// <returns>What it is.</returns>
    public static ImageInfo Inspect(byte[] data)
    {
        if (data.Length == 0) { throw Bad("The file is empty."); }
        if (data.Length > MaxBytes) { throw Bad($"The file is {data.Length / 1024 / 1024.0:0.#} MB; at most {MaxBytes / 1024 / 1024} MB is accepted."); }
        var info = data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 ? Png(data)
            : data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF ? Jpeg(data)
            : data.Length >= 12 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P' ? WebP(data)
            : throw Bad("The file is not a JPEG, PNG or WebP image (SVG, scripts, executables and other formats are not accepted).");
        if (info.Width < MinSide || info.Height < MinSide) { throw Bad($"The image is {info.Width} x {info.Height} pixels; at least {MinSide} x {MinSide} is needed."); }
        if (info.Width > MaxSide || info.Height > MaxSide || (long)info.Width * info.Height > MaxPixels) { throw Bad($"The image is {info.Width} x {info.Height} pixels; at most {MaxSide} x {MaxSide} (and {MaxPixels / 1_000_000} megapixels) is accepted."); }
        return info;
    }

    private static FranchiseException Bad(string why) => new(FranchiseError.Invalid, why);

    private static uint Be32(byte[] d, int p) => (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]);

    private static int Le16(byte[] d, int p) => d[p] | (d[p + 1] << 8);

    private static int Le24(byte[] d, int p) => d[p] | (d[p + 1] << 8) | (d[p + 2] << 16);

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) { c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; }
            table[n] = c;
        }

        return table;
    }

    private static uint Crc(byte[] d, int start, int count)
    {
        var c = 0xFFFFFFFFu;
        for (var i = start; i < start + count; i++) { c = CrcTable[(c ^ d[i]) & 0xFF] ^ (c >> 8); }
        return c ^ 0xFFFFFFFFu;
    }

    private static ImageInfo Png(byte[] d)
    {
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (d.Length < 33 || !d.AsSpan(0, 8).SequenceEqual(signature)) { throw Bad("The PNG file is damaged (bad signature)."); }
        var pos = 8;
        int width = 0, height = 0;
        var first = true;
        var idat = false;
        while (true)
        {
            if (pos + 12 > d.Length) { throw Bad("The PNG file is truncated."); }
            var length = Be32(d, pos);
            if (length > int.MaxValue - 12 || pos + 12 + (long)length > d.Length) { throw Bad("The PNG file is damaged (a chunk runs past the end)."); }
            var len = (int)length;
            var type = System.Text.Encoding.ASCII.GetString(d, pos + 4, 4);
            if (Crc(d, pos + 4, len + 4) != Be32(d, pos + 8 + len)) { throw Bad($"The PNG file is damaged (checksum mismatch in {type})."); }
            if (first)
            {
                if (type != "IHDR" || len != 13) { throw Bad("The PNG file is damaged (no header first)."); }
                var w = Be32(d, pos + 8);
                var h = Be32(d, pos + 12);
                if (w == 0 || h == 0 || w > 1_000_000 || h > 1_000_000) { throw Bad("The PNG file reports impossible dimensions."); }
                width = (int)w;
                height = (int)h;
                int depth = d[pos + 16], color = d[pos + 17];
                var valid = color switch { 0 => depth is 1 or 2 or 4 or 8 or 16, 2 or 4 or 6 => depth is 8 or 16, 3 => depth is 1 or 2 or 4 or 8, _ => false };
                if (!valid || d[pos + 18] != 0 || d[pos + 19] != 0 || d[pos + 20] > 1) { throw Bad("The PNG file is damaged (invalid header values)."); }
                first = false;
            }
            else if (type == "acTL") { throw Bad("Animated PNG files are not supported; use a still image."); }
            else if (type == "IDAT") { idat = true; }
            else if (type == "IHDR") { throw Bad("The PNG file is damaged (a second header)."); }

            pos += 12 + len;
            if (type == "IEND")
            {
                if (len != 0 || !idat) { throw Bad("The PNG file is damaged (no image data)."); }
                if (pos != d.Length) { throw Bad("The PNG file has extra data after its end, which is not accepted."); }
                return new ImageInfo("image/png", "png", width, height);
            }
        }
    }

    private static ImageInfo Jpeg(byte[] d)
    {
        var pos = 2;
        int width = 0, height = 0;
        bool frame = false, scan = false;
        while (pos < d.Length)
        {
            if (d[pos] != 0xFF) { throw Bad("The JPEG file is damaged (expected a marker)."); }
            while (pos + 1 < d.Length && d[pos + 1] == 0xFF) { pos++; }
            if (pos + 1 >= d.Length) { break; }
            var marker = d[pos + 1];
            pos += 2;
            if (marker == 0xD9)
            {
                if (!frame || !scan) { throw Bad("The JPEG file is damaged (no image data)."); }
                if (pos != d.Length) { throw Bad("The JPEG file has extra data after its end, which is not accepted."); }
                return new ImageInfo("image/jpeg", "jpg", width, height);
            }

            if (marker is 0x00 or 0x01 or 0xD8 or (>= 0xD0 and <= 0xD7)) { throw Bad("The JPEG file is damaged (unexpected marker)."); }
            if (pos + 2 > d.Length) { throw Bad("The JPEG file is truncated."); }
            var seg = (d[pos] << 8) | d[pos + 1];
            if (seg < 2 || pos + seg > d.Length) { throw Bad("The JPEG file is damaged (a segment runs past the end)."); }
            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                if (seg < 8 || d[pos + 2] != 8) { throw Bad("The JPEG file uses an unsupported precision."); }
                height = (d[pos + 3] << 8) | d[pos + 4];
                width = (d[pos + 5] << 8) | d[pos + 6];
                var components = d[pos + 7];
                if (width == 0 || height == 0 || components is not (1 or 3)) { throw Bad("The JPEG file is damaged or uses an unsupported colour model."); }
                frame = true;
            }
            else if (marker is 0xC3 or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF))
            {
                throw Bad("This kind of JPEG (lossless, arithmetic or hierarchical) is not supported by browsers; export it as a normal JPEG.");
            }

            pos += seg;
            if (marker == 0xDA)
            {
                if (!frame) { throw Bad("The JPEG file is damaged (image data before the frame header)."); }
                scan = true;
                while (pos < d.Length)
                {
                    if (d[pos] != 0xFF) { pos++; continue; }
                    if (pos + 1 >= d.Length) { throw Bad("The JPEG file is truncated."); }
                    var next = d[pos + 1];
                    if (next == 0x00 || (next >= 0xD0 && next <= 0xD7)) { pos += 2; continue; }
                    if (next == 0xFF) { pos++; continue; }
                    break;
                }
            }
        }

        throw Bad("The JPEG file is truncated (no end marker).");
    }

    private static ImageInfo WebP(byte[] d)
    {
        var riff = (long)Le16(d, 4) + ((long)Le16(d, 6) << 16);
        if (riff + 8 != d.Length) { throw Bad("The WebP file is damaged (its size does not match, or data follows its end)."); }
        var pos = 12;
        int width = 0, height = 0, canvasW = 0, canvasH = 0;
        var image = false;
        var extended = false;
        while (pos < d.Length)
        {
            if (pos + 8 > d.Length) { throw Bad("The WebP file is truncated."); }
            var fourcc = System.Text.Encoding.ASCII.GetString(d, pos, 4);
            var size = (long)Le16(d, pos + 4) + ((long)Le16(d, pos + 6) << 16);
            var data = pos + 8;
            if (data + size > d.Length) { throw Bad("The WebP file is damaged (a chunk runs past the end)."); }
            var s = (int)size;
            switch (fourcc)
            {
                case "VP8X":
                    if (s < 10) { throw Bad("The WebP file is damaged (short header)."); }
                    if ((d[data] & 0x02) != 0) { throw Bad("Animated WebP files are not supported; use a still image."); }
                    canvasW = Le24(d, data + 4) + 1;
                    canvasH = Le24(d, data + 7) + 1;
                    extended = true;
                    break;
                case "ANIM" or "ANMF":
                    throw Bad("Animated WebP files are not supported; use a still image.");
                case "VP8 ":
                    if (s < 10 || (d[data] & 1) != 0 || d[data + 3] != 0x9D || d[data + 4] != 0x01 || d[data + 5] != 0x2A) { throw Bad("The WebP file is damaged (bad lossy frame)."); }
                    width = Le16(d, data + 6) & 0x3FFF;
                    height = Le16(d, data + 8) & 0x3FFF;
                    image = true;
                    break;
                case "VP8L":
                    if (s < 5 || d[data] != 0x2F) { throw Bad("The WebP file is damaged (bad lossless frame)."); }
                    var bits = (uint)(d[data + 1] | (d[data + 2] << 8) | (d[data + 3] << 16)) | ((uint)d[data + 4] << 24);
                    width = (int)((bits & 0x3FFF) + 1);
                    height = (int)(((bits >> 14) & 0x3FFF) + 1);
                    image = true;
                    break;
            }

            pos = data + s + (s & 1);
        }

        if (pos != d.Length || !image || width == 0 || height == 0) { throw Bad("The WebP file is damaged (no image data)."); }
        if (extended && (canvasW != width || canvasH != height)) { throw Bad("The WebP file is damaged (canvas and image sizes differ)."); }
        return new ImageInfo("image/webp", "webp", width, height);
    }
}
