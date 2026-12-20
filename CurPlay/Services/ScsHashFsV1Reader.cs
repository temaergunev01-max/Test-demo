using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace CurPlay.Services;

/// <summary>
/// Small read-only reader for the HashFS v1 archives used by ETS2 1.43.
/// It also accepts ZIP-packed .scs files. It intentionally reads only the requested file.
/// </summary>
internal sealed class ScsHashFsV1Reader : IDisposable
{
    private const int V1EntrySize = 32;
    private const int MaximumEntryBytes = 64 * 1024 * 1024;
    private readonly FileStream _stream;
    private readonly Dictionary<ulong, Entry> _entries = new();
    private readonly ZipArchive? _zip;
    private readonly ushort _salt;

    private readonly record struct Entry(ulong Offset, uint Flags, uint Size, uint StoredSize);

    public ScsHashFsV1Reader(string path)
    {
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Span<byte> header = stackalloc byte[20];
            ReadExactly(_stream, header);
            if (header[..4].SequenceEqual("PK\x03\x04"u8) || header[..4].SequenceEqual("PK\x05\x06"u8))
            {
                _stream.Position = 0;
                _zip = new ZipArchive(_stream, ZipArchiveMode.Read, leaveOpen: true);
                return;
            }

            if (!header[..4].SequenceEqual("SCS#"u8))
                throw new InvalidDataException("Файл не является SCS/HashFS архивом.");

            var version = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
            _salt = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
            if (version != 1)
                throw new NotSupportedException($"Архив HashFS версии {version}; для ETS2 1.43 ожидается версия 1.");
            if (!header.Slice(8, 4).SequenceEqual("CITY"u8))
                throw new InvalidDataException("Неизвестный алгоритм индекса SCS.");

            var count = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
            var tableOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
            if (count > 5_000_000)
                throw new InvalidDataException("Некорректное количество записей в архиве.");
            var tableLength = checked((long)count * V1EntrySize);
            if (tableOffset > _stream.Length || tableLength > _stream.Length - tableOffset)
                throw new InvalidDataException("Таблица SCS выходит за границы архива.");

            _stream.Position = tableOffset;
            Span<byte> record = stackalloc byte[V1EntrySize];
            for (uint i = 0; i < count; i++)
            {
                ReadExactly(_stream, record);
                var hash = BinaryPrimitives.ReadUInt64LittleEndian(record);
                var offset = BinaryPrimitives.ReadUInt64LittleEndian(record[8..]);
                var flags = BinaryPrimitives.ReadUInt32LittleEndian(record[16..]);
                var size = BinaryPrimitives.ReadUInt32LittleEndian(record[24..]);
                var stored = BinaryPrimitives.ReadUInt32LittleEndian(record[28..]);
                _entries[hash] = new Entry(offset, flags, size, stored);
            }
        }
        catch
        {
            _stream.Dispose();
            throw;
        }
    }

    public byte[]? ReadFile(string path)
    {
        var normalized = path.Replace('\\', '/').Trim('/');
        if (_zip is not null)
        {
            var entry = _zip.GetEntry(normalized)
                ?? _zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, normalized, StringComparison.OrdinalIgnoreCase));
            if (entry is null) return null;
            if (entry.Length > MaximumEntryBytes) throw new InvalidDataException("Файл в архиве слишком большой.");
            using var input = entry.Open();
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }

        var hashInput = _salt == 0 ? normalized : _salt.ToString(System.Globalization.CultureInfo.InvariantCulture) + normalized;
        var hash = CityHash64(Encoding.UTF8.GetBytes(hashInput));
        if (!_entries.TryGetValue(hash, out var item) || (item.Flags & 1) != 0)
            return null;
        if (item.Size > MaximumEntryBytes || item.StoredSize > MaximumEntryBytes)
            throw new InvalidDataException("Запрошенный файл в архиве превышает допустимый размер.");
        if (item.Offset > (ulong)_stream.Length || item.StoredSize > (ulong)_stream.Length - item.Offset)
            throw new InvalidDataException("Данные файла выходят за границы архива.");

        var packed = new byte[checked((int)item.StoredSize)];
        _stream.Position = checked((long)item.Offset);
        ReadExactly(_stream, packed);
        if ((item.Flags & 2) == 0)
        {
            if (item.Size != item.StoredSize)
                throw new InvalidDataException("Размер несжатого файла в индексе не совпадает.");
            return packed;
        }

        using var source = new MemoryStream(packed, writable: false);
        using var zlib = new ZLibStream(source, CompressionMode.Decompress);
        using var outputStream = new MemoryStream((int)item.Size);
        zlib.CopyTo(outputStream);
        if (outputStream.Length != item.Size)
            throw new InvalidDataException("Распакованный размер файла не совпадает с индексом SCS.");
        return outputStream.ToArray();
    }

    private static void ReadExactly(Stream stream, Span<byte> destination)
    {
        var read = 0;
        while (read < destination.Length)
        {
            var count = stream.Read(destination[read..]);
            if (count == 0) throw new EndOfStreamException("Архив SCS оборван.");
            read += count;
        }
    }

    public void Dispose()
    {
        _zip?.Dispose();
        _stream.Dispose();
    }

    private const ulong K0 = 0xc3a5c85c97cb3127;
    private const ulong K1 = 0xb492b66fbe98f273;
    private const ulong K2 = 0x9ae16a3b2f90404f;
    private const ulong K3 = 0xc949d7c7509e6557;

    private static ulong Fetch64(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadUInt64LittleEndian(s.Slice(p, 8));
    private static ulong Fetch32(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(p, 4));
    private static ulong Rotate(ulong value, int shift) => BitOperations.RotateRight(value, shift);
    private static ulong ShiftMix(ulong value) => value ^ (value >> 47);

    private static ulong HashLen16(ulong u, ulong v)
    {
        unchecked
        {
            const ulong mul = 0x9ddfea08eb382d69;
            var a = (u ^ v) * mul;
            a ^= a >> 47;
            var b = (v ^ a) * mul;
            b ^= b >> 47;
            return b * mul;
        }
    }

    private static ulong HashLen0To16(ReadOnlySpan<byte> s)
    {
        var len = s.Length;
        var n = (ulong)len;
        if (len > 8)
        {
            var a = Fetch64(s, 0);
            var b = Fetch64(s, len - 8);
            return HashLen16(a, Rotate(unchecked(b + n), len)) ^ b;
        }
        if (len >= 4)
        {
            var a = Fetch32(s, 0);
            return HashLen16(unchecked(n + (a << 3)), Fetch32(s, len - 4));
        }
        if (len > 0)
        {
            var a = (ulong)s[0];
            var b = (ulong)s[len >> 1];
            var c = (ulong)s[len - 1];
            var y = unchecked(a + (b << 8));
            var z = unchecked(n + (c << 2));
            return unchecked(ShiftMix(unchecked(y * K2) ^ unchecked(z * K3)) * K2);
        }
        return K2;
    }

    private static ulong HashLen17To32(ReadOnlySpan<byte> s)
    {
        unchecked
        {
            var len = (ulong)s.Length;
            var a = Fetch64(s, 0) * K1;
            var b = Fetch64(s, 8);
            var c = Fetch64(s, s.Length - 8) * K2;
            var d = Fetch64(s, s.Length - 16) * K0;
            return HashLen16(
                Rotate(a - b, 43) + Rotate(c, 30) + d,
                a + Rotate(b ^ K3, 20) - c + len);
        }
    }

    private static ulong HashLen33To64(ReadOnlySpan<byte> s)
    {
        unchecked
        {
            var len = (ulong)s.Length;
            var z = Fetch64(s, 24);
            var a = Fetch64(s, 0) + (len + Fetch64(s, s.Length - 16)) * K0;
            var b = Rotate(a + z, 52);
            var c = Rotate(a, 37);
            a += Fetch64(s, 8);
            c += Rotate(a, 7);
            a += Fetch64(s, 16);
            var vf = a + z;
            var vs = b + Rotate(a, 31) + c;
            a = Fetch64(s, 16) + Fetch64(s, s.Length - 32);
            z = Fetch64(s, s.Length - 8);
            b = Rotate(a + z, 52);
            c = Rotate(a, 37);
            a += Fetch64(s, s.Length - 24);
            c += Rotate(a, 7);
            a += Fetch64(s, s.Length - 16);
            var wf = a + z;
            var ws = b + Rotate(a, 31) + c;
            var r = ShiftMix((vf + ws) * K2 + (wf + vs) * K0);
            return ShiftMix(r * K0 + vs) * K2;
        }
    }

    private static (ulong, ulong) WeakHashLen32WithSeeds(ReadOnlySpan<byte> s, int pos, ulong a, ulong b)
    {
        unchecked
        {
            var w = Fetch64(s, pos);
            var x = Fetch64(s, pos + 8);
            var y = Fetch64(s, pos + 16);
            var z = Fetch64(s, pos + 24);
            a += w;
            b = Rotate(b + a + z, 21);
            var c = a;
            a += x + y;
            b += Rotate(a, 44);
            return (a + z, b + c);
        }
    }

    private static ulong CityHash64(ReadOnlySpan<byte> s)
    {
        var len = s.Length;
        if (len <= 16) return HashLen0To16(s);
        if (len <= 32) return HashLen17To32(s);
        if (len <= 64) return HashLen33To64(s);

        unchecked
        {
            var n = (ulong)len;
            var x = Fetch64(s, len - 40);
            var y = Fetch64(s, len - 16) + Fetch64(s, len - 56);
            var z = HashLen16(Fetch64(s, len - 48) + n, Fetch64(s, len - 24));
            var v = WeakHashLen32WithSeeds(s, len - 64, n, z);
            var w = WeakHashLen32WithSeeds(s, len - 32, y + K1, x);
            x = x * K1 + Fetch64(s, 0);
            var chunks = (len - 1) / 64;
            for (var chunk = 0; chunk < chunks; chunk++)
            {
                var pos = chunk * 64;
                x = Rotate(x + y + v.Item1 + Fetch64(s, pos + 8), 37) * K1;
                y = Rotate(y + v.Item2 + Fetch64(s, pos + 48), 42) * K1;
                x ^= w.Item2;
                y += v.Item1 + Fetch64(s, pos + 40);
                z = Rotate(z + w.Item1, 33) * K1;
                v = WeakHashLen32WithSeeds(s, pos, v.Item2 * K1, x + w.Item1);
                w = WeakHashLen32WithSeeds(s, pos + 32, z + w.Item2, y + Fetch64(s, pos + 16));
                (z, x) = (x, z);
            }
            return HashLen16(
                HashLen16(v.Item1, w.Item1) + ShiftMix(y) * K1 + z,
                HashLen16(v.Item2, w.Item2) + x);
        }
    }
}
