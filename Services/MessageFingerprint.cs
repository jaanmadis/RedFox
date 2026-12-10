using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace RedFox.Services;

public static class MessageFingerprint
{
    // Version 1: length-prefixed UTF-8 sender, signed int64 Unix milliseconds,
    // length-prefixed UTF-8 text. Integers are big-endian. Preserve exact text.
    public static string Create(string sender, long timestamp, string text)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void AppendText(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }
        AppendText(sender);
        Span<byte> time = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(time, timestamp);
        hash.AppendData(time);
        AppendText(text);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
