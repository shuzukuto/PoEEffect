using System.Buffers.Binary;
using System.Text;

namespace PoeRedux.Services;

public sealed record DdsImage(int Width, int Height, byte[] RgbaPixels);

/// <summary>Decodes uncompressed 32-bit RGBA/BGRA DDS icon textures (DX10 DXGI 28/29/87/91 and legacy RGB32).</summary>
public static class DdsReader
{
    public static DdsImage? TryDecode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 128)
            return null;

        if (data[0] != (byte)'D' || data[1] != (byte)'D' || data[2] != (byte)'S' || data[3] != (byte)' ')
            return null;

        int height = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12, 4));
        int width = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(16, 4));
        if (width <= 0 || height <= 0 || width > 1024 || height > 1024)
            return null;

        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(80, 4));
        var fourCc = data.Slice(84, 4);
        bool isDx10 = (pfFlags & 0x4) != 0
            && fourCc[0] == (byte)'D' && fourCc[1] == (byte)'X' && fourCc[2] == (byte)'1' && fourCc[3] == (byte)'0';

        int pixelOffset;
        bool swapRedBlue;

        if (isDx10)
        {
            if (data.Length < 148)
                return null;
            uint dxgi = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(128, 4));
            if (dxgi is 28 or 29) // R8G8B8A8_UNORM / SRGB
                swapRedBlue = false;
            else if (dxgi is 87 or 91) // B8G8R8A8_UNORM / SRGB
                swapRedBlue = true;
            else
                return null;
            pixelOffset = 148;
        }
        else if ((pfFlags & 0x40) != 0) // DDPF_RGB
        {
            uint bitCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(88, 4));
            if (bitCount != 32)
                return null;
            uint rMask = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(92, 4));
            swapRedBlue = rMask == 0x00FF0000;
            pixelOffset = 128;
        }
        else
        {
            return null;
        }

        int byteCount = checked(width * height * 4);
        if (data.Length < pixelOffset + byteCount)
            return null;

        var rgba = data.Slice(pixelOffset, byteCount).ToArray();
        if (swapRedBlue)
        {
            for (int i = 0; i < rgba.Length; i += 4)
                (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        }

        return new DdsImage(width, height, rgba);
    }
}
