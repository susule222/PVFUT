using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;
using Cn100Outer;

namespace PvfUtility.SpeedOpt;

public static class CryptoAndHashOpt
{
    // Slicing-by-8 tables matching PvfAlgorithmHelper CRC32 polynomial (0xEDB88320 reflected)
    private static readonly uint[] CrcT0;
    private static readonly uint[] CrcT1;
    private static readonly uint[] CrcT2;
    private static readonly uint[] CrcT3;
    private static readonly uint[] CrcT4;
    private static readonly uint[] CrcT5;
    private static readonly uint[] CrcT6;
    private static readonly uint[] CrcT7;

    static CryptoAndHashOpt()
    {
        CrcT0 = new uint[256];
        // Build exact same T0 as PvfAlgorithmHelper static ctor
        uint num = 1u;
        for (uint num2 = 128u; num2 != 0; num2 >>= 1)
        {
            uint num3 = (num & 1) != 0 ? 0xEDB88320u : 0u;
            num = (num >> 1) ^ num3;
            uint num4 = 0u;
            uint num5 = num2;
            uint num6 = num2 * 2;
            do
            {
                CrcT0[num5] = CrcT0[num4] ^ num;
                num5 += num6;
                num4 += num6;
            } while (num4 < 256);
        }

        CrcT1 = new uint[256];
        CrcT2 = new uint[256];
        CrcT3 = new uint[256];
        CrcT4 = new uint[256];
        CrcT5 = new uint[256];
        CrcT6 = new uint[256];
        CrcT7 = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            uint c = CrcT0[i];
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT1[i] = c;
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT2[i] = c;
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT3[i] = c;
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT4[i] = c;
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT5[i] = c;
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT6[i] = c;
            c = (c >> 8) ^ CrcT0[c & 0xFF]; CrcT7[i] = c;
        }
    }

    public static uint CreateBuffKey(byte[] sourceBytes, int trueLen, uint fileNameBytesHash)
    {
        if (sourceBytes == null || trueLen <= 0) return fileNameBytesHash;
        return CreateBuffKeySpan(sourceBytes.AsSpan(0, trueLen), fileNameBytesHash);
    }

    public static uint CreateBuffKeySpan(ReadOnlySpan<byte> src, uint fileNameBytesHash)
    {
        uint crc = ~fileNameBytesHash;
        int len = src.Length & ~3;
        int i = 0;

        uint[] t0 = CrcT0, t1 = CrcT1, t2 = CrcT2, t3 = CrcT3;
        uint[] t4 = CrcT4, t5 = CrcT5, t6 = CrcT6, t7 = CrcT7;

        ref byte r = ref MemoryMarshal.GetReference(src);
        while (i + 8 <= len)
        {
            uint one = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref r, i)) ^ crc;
            uint two = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref r, i + 4));
            crc = t7[one & 0xFF] ^
                  t6[(one >> 8) & 0xFF] ^
                  t5[(one >> 16) & 0xFF] ^
                  t4[one >> 24] ^
                  t3[two & 0xFF] ^
                  t2[(two >> 8) & 0xFF] ^
                  t1[(two >> 16) & 0xFF] ^
                  t0[two >> 24];
            i += 8;
        }

        while (i < len)
        {
            uint one = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref r, i)) ^ crc;
            crc = t3[one & 0xFF] ^
                  t2[(one >> 8) & 0xFF] ^
                  t1[(one >> 16) & 0xFF] ^
                  t0[one >> 24];
            i += 4;
        }

        return ~crc;
    }

    public static byte[] DecryptionPvf(byte[] sourceBytes, int len, uint checksum)
    {
        if (len <= 0) return Array.Empty<byte>();
        byte[] dst = new byte[len];
        DecryptToSpan(sourceBytes.AsSpan(0, len), dst.AsSpan(0, len), checksum);
        return dst;
    }

    public static byte[] EncryptionPvf(byte[] sourceBytes, int len, uint checksum)
    {
        int num = (len + 3) & -4;
        if (num <= 0) return Array.Empty<byte>();
        byte[] dst = new byte[num];
        if (sourceBytes.Length >= num)
        {
            EncryptToSpan(sourceBytes.AsSpan(0, num), dst.AsSpan(0, num), checksum);
        }
        else
        {
            // Match exact original behavior for non-multiple-of-4 callers
            int full = len & ~3;
            if (full > 0)
                EncryptToSpan(sourceBytes.AsSpan(0, full), dst.AsSpan(0, full), checksum);
            if (full < len)
            {
                uint tail = 0;
                for (int k = 0; k < len - full; k++)
                    tail |= (uint)sourceBytes[full + k] << (k * 8);
                uint enc = BitOperations.RotateLeft(tail, 6) ^ checksum ^ 0x81A79011u;
                Unsafe.WriteUnaligned(ref dst[full], enc);
            }
        }
        return dst;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DecryptInPlace(Span<byte> buf, uint checksum)
    {
        DecryptToSpan(buf, buf, checksum);
    }

    public static void DecryptToSpan(ReadOnlySpan<byte> src, Span<byte> dst, uint checksum)
    {
        int u32Count = src.Length >> 2;
        uint key = 0x81A79011u ^ checksum;
        ref uint rSrc = ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetReference(src));
        ref uint rDst = ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetReference(dst));
        int i = 0;

        if (Avx2.IsSupported && u32Count >= 8)
        {
            Vector256<uint> vKey = Vector256.Create(key);
            int limit = u32Count - 8;
            for (; i <= limit; i += 8)
            {
                Vector256<uint> v = Unsafe.ReadUnaligned<Vector256<uint>>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rSrc, i)));
                v = Avx2.Xor(v, vKey);
                v = Avx2.Or(Avx2.ShiftRightLogical(v, 6), Avx2.ShiftLeftLogical(v, 26));
                Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rDst, i)), v);
            }
        }
        else if (Sse2.IsSupported && u32Count >= 4)
        {
            Vector128<uint> vKey = Vector128.Create(key);
            int limit = u32Count - 4;
            for (; i <= limit; i += 4)
            {
                Vector128<uint> v = Unsafe.ReadUnaligned<Vector128<uint>>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rSrc, i)));
                v = Sse2.Xor(v, vKey);
                v = Sse2.Or(Sse2.ShiftRightLogical(v, 6), Sse2.ShiftLeftLogical(v, 26));
                Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rDst, i)), v);
            }
        }

        for (; i < u32Count; i++)
        {
            uint v = Unsafe.ReadUnaligned<uint>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rSrc, i))) ^ key;
            Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rDst, i)), BitOperations.RotateRight(v, 6));
        }
    }

    public static void EncryptToSpan(ReadOnlySpan<byte> src, Span<byte> dst, uint checksum)
    {
        int u32Count = src.Length >> 2;
        uint key = 0x81A79011u ^ checksum;
        ref uint rSrc = ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetReference(src));
        ref uint rDst = ref Unsafe.As<byte, uint>(ref Unsafe.Add(ref MemoryMarshal.GetReference(dst), 0));
        int i = 0;

        if (Avx2.IsSupported && u32Count >= 8)
        {
            Vector256<uint> vKey = Vector256.Create(key);
            int limit = u32Count - 8;
            for (; i <= limit; i += 8)
            {
                Vector256<uint> v = Unsafe.ReadUnaligned<Vector256<uint>>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rSrc, i)));
                v = Avx2.Or(Avx2.ShiftLeftLogical(v, 6), Avx2.ShiftRightLogical(v, 26));
                v = Avx2.Xor(v, vKey);
                Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rDst, i)), v);
            }
        }
        else if (Sse2.IsSupported && u32Count >= 4)
        {
            Vector128<uint> vKey = Vector128.Create(key);
            int limit = u32Count - 4;
            for (; i <= limit; i += 4)
            {
                Vector128<uint> v = Unsafe.ReadUnaligned<Vector128<uint>>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rSrc, i)));
                v = Sse2.Or(Sse2.ShiftLeftLogical(v, 6), Sse2.ShiftRightLogical(v, 26));
                v = Sse2.Xor(v, vKey);
                Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rDst, i)), v);
            }
        }

        for (; i < u32Count; i++)
        {
            uint v = Unsafe.ReadUnaligned<uint>(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rSrc, i)));
            Unsafe.WriteUnaligned(ref Unsafe.As<uint, byte>(ref Unsafe.Add(ref rDst, i)), BitOperations.RotateLeft(v, 6) ^ key);
        }
    }

    public static uint GetFileNameHashCode(IEnumerable<byte> dataBytes)
    {
        if (dataBytes is byte[] arr)
            return GetFileNameHashCodeSpan(arr);
        if (dataBytes is ArraySegment<byte> seg)
            return GetFileNameHashCodeSpan(seg.AsSpan());
        uint h = 5381u;
        foreach (byte b in dataBytes)
        {
            h = 33u * h + b;
        }
        return h * 33u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetFileNameHashCodeSpan(ReadOnlySpan<byte> dataBytes)
    {
        uint h = 5381u;
        for (int i = 0; i < dataBytes.Length; i++)
        {
            h = 33u * h + dataBytes[i];
        }
        return h * 33u;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool BytesEquals(byte[] b1, byte[] b2)
    {
        if (ReferenceEquals(b1, b2)) return true;
        if (b1 == null || b2 == null) return false;
        return b1.AsSpan().SequenceEqual(b2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SeedV1(ReadOnlySpan<char> key)
    {
        int k0 = (byte)key[0];
        int k1 = (byte)key[1];
        int k2 = (byte)key[2];
        int k3 = (byte)key[3];
        return 866031377 * (k0 ^ 0x20) + 915 * ((k3 ^ 0x20) + 915 * ((k2 ^ 0x20) + 915 * (k1 ^ 0x20)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SeedV2(ReadOnlySpan<char> key)
    {
        int k0 = (byte)key[0];
        int k1 = (byte)key[1];
        int k2 = (byte)key[2];
        int k3 = (byte)key[3];
        return 1988257537 * k0 + 449 * (k3 + 449 * (k2 + 449 * k1));
    }

    public static void LcgXor(string key, byte[] buffer, int addend)
    {
        if (string.IsNullOrEmpty(key) || buffer == null || buffer.Length == 0)
            return;
        LcgXorSpan(key, buffer.AsSpan(), addend);
    }

    public static void LcgXorSpan(string key, Span<byte> buffer, int addend)
    {
        if (string.IsNullOrEmpty(key) || buffer.Length == 0)
            return;

        int seed;
        if (key.Length >= 4)
        {
            seed = Cn100._session == 2 ? SeedV2(key.AsSpan()) : SeedV1(key.AsSpan());
        }
        else
        {
            byte[] kb = Encoding.ASCII.GetBytes(key);
            seed = Cn100._session == 2 ? Cn100.SeedV2(kb) : Cn100.SeedV1(kb);
        }
        StreamXorSeedSpan(buffer, seed, addend);
    }

    public static void StreamXor(byte[] data)
    {
        if (data == null || data.Length == 0) return;
        StreamXorSeedSpan(data.AsSpan(), unchecked((int)447656710u), 2531011);
    }

    public static void StreamXorSeed(byte[] data, int seed, int addend)
    {
        if (data == null || data.Length == 0) return;
        StreamXorSeedSpan(data.AsSpan(), seed, addend);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void StreamXorSeedSpan(Span<byte> data, int seed, int addend)
    {
        int len = data.Length;
        int u32Count = len >> 2;
        ref uint r = ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetReference(data));
        int s = seed;
        int a = addend;

        for (int i = 0; i < u32Count; i++)
        {
            int s1 = unchecked(214013 * s + a);
            s = unchecked(214013 * s1 + a);
            uint k = unchecked((uint)(((s >> 16) & 0xFFFF) + (s1 & -65536)));
            ref uint target = ref Unsafe.Add(ref r, i);
            target = Unsafe.ReadUnaligned<uint>(ref Unsafe.As<uint, byte>(ref target)) ^ k;
        }

        int rem = len - (u32Count << 2);
        if (rem > 0)
        {
            int s1 = unchecked(214013 * s + a);
            int s2 = unchecked(214013 * s1 + a);
            uint k = unchecked((uint)((s1 & -65536) + ((s2 >> 16) & 0xFFFF)));
            int baseOff = u32Count << 2;
            for (int j = 0; j < rem; j++)
            {
                data[baseOff + j] ^= (byte)(k >> (j * 8));
            }
        }
    }
}
