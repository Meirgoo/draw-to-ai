using System.Buffers.Binary;
using System.Text;

namespace DrawToAi.Backend.Audio;

internal static class WavHeaderHelper
{
    /// <summary>
    /// Fixes placeholder RIFF/data chunk sizes (common when sox writes WAV to stdout pipe).
    /// </summary>
    public static byte[] EnsureValidLengths(byte[] wavBytes)
    {
        if (wavBytes.Length < 44)
        {
            return wavBytes;
        }

        // Check "RIFF" and "WAVE"
        if (Encoding.ASCII.GetString(wavBytes, 0, 4) != "RIFF" ||
            Encoding.ASCII.GetString(wavBytes, 8, 4) != "WAVE")
        {
            return wavBytes;
        }

        var result = (byte[])wavBytes.Clone();
        uint riffSize = (uint)(result.Length - 8);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), riffSize);

        // Locate "data" subchunk starting at offset 12
        int offset = 12;
        while (offset + 8 <= result.Length)
        {
            string chunkId = Encoding.ASCII.GetString(result, offset, 4);
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(offset + 4, 4));
            if (chunkId == "data")
            {
                uint actualDataSize = (uint)(result.Length - (offset + 8));
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset + 4, 4), actualDataSize);
                break;
            }

            if (chunkSize == 0 || chunkSize == uint.MaxValue)
            {
                break;
            }

            offset += 8 + (int)chunkSize + ((int)chunkSize % 2);
        }

        return result;
    }
}
