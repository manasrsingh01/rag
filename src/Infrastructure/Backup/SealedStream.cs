using System.Buffers.Binary;
using System.Security.Cryptography;
using LocalRag.Application;

namespace LocalRag.Infrastructure.Backup;

/// <summary>
/// The backup file format: a header, then blocks of AES-256-GCM. The key comes from the password and a random salt, so it is
/// never used for another file and a block number is a safe nonce. The last block is marked, so a file that was cut off is noticed.
/// </summary>
internal static class SealedFormat
{
    public static readonly byte[] Magic = "LocalRagBackup1\n"u8.ToArray();
    public const int BlockSize = 1 << 20, TagSize = 16, SaltSize = 16, HeaderSize = 16 + SaltSize + 4;
    public const int Iterations = 600_000; // the OWASP recommendation for PBKDF2 with SHA-256
    public const int MaxIterations = 10_000_000; // a crafted file must not keep this Mac busy for hours

    public static AesGcm Key(string password, ReadOnlySpan<byte> salt, int iterations)
    {
        Span<byte> key = stackalloc byte[32];
        try
        {
            Rfc2898DeriveBytes.Pbkdf2(password.Normalize(), salt, key, iterations, HashAlgorithmName.SHA256);
            return new AesGcm(key, TagSize);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static void Nonce(Span<byte> nonce, ulong block)
    {
        nonce.Clear();
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], block);
    }
}

internal sealed class SealingStream : Stream
{
    private readonly Stream _output;
    private readonly AesGcm _aes;
    private readonly byte[] _context = new byte[SealedFormat.HeaderSize + 1];
    private readonly byte[] _plain = new byte[SealedFormat.BlockSize];
    private readonly byte[] _sealed = new byte[4 + SealedFormat.BlockSize + SealedFormat.TagSize];
    private int _used;
    private ulong _block;

    public SealingStream(Stream output, string password, int iterations = SealedFormat.Iterations)
    {
        _output = output;
        SealedFormat.Magic.CopyTo(_context, 0);
        RandomNumberGenerator.Fill(_context.AsSpan(16, SealedFormat.SaltSize));
        BinaryPrimitives.WriteInt32BigEndian(_context.AsSpan(32), iterations);
        _aes = SealedFormat.Key(password, _context.AsSpan(16, SealedFormat.SaltSize), iterations);
        output.Write(_context, 0, SealedFormat.HeaderSize);
    }

    public override void Write(ReadOnlySpan<byte> data)
    {
        while (data.Length > 0)
        {
            if (_used == _plain.Length) Seal(last: false);
            var take = Math.Min(data.Length, _plain.Length - _used);
            data[..take].CopyTo(_plain.AsSpan(_used));
            _used += take;
            data = data[take..];
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <summary>Without this call the file has no last block and is refused, so a backup that stopped halfway is never mistaken for a good one.</summary>
    public void Finish() => Seal(last: true);

    private void Seal(bool last)
    {
        _context[^1] = last ? (byte)1 : (byte)0;
        Span<byte> nonce = stackalloc byte[12];
        SealedFormat.Nonce(nonce, _block++);
        BinaryPrimitives.WriteInt32BigEndian(_sealed, _used);
        _aes.Encrypt(nonce, _plain.AsSpan(0, _used), _sealed.AsSpan(4, _used), _sealed.AsSpan(4 + _used, SealedFormat.TagSize), _context);
        _output.Write(_sealed, 0, 4 + _used + SealedFormat.TagSize);
        _used = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _aes.Dispose(); CryptographicOperations.ZeroMemory(_plain); }
        base.Dispose(disposing);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

internal sealed class OpeningStream : Stream
{
    private readonly Stream _input;
    private readonly AesGcm _aes;
    private readonly byte[] _context = new byte[SealedFormat.HeaderSize + 1];
    private readonly byte[] _plain = new byte[SealedFormat.BlockSize];
    private readonly byte[] _sealed = new byte[SealedFormat.BlockSize + SealedFormat.TagSize];
    private int _size, _used;
    private ulong _block;
    private bool _ended;

    public OpeningStream(Stream input, string password)
    {
        _input = input;
        if (input.ReadAtLeast(_context.AsSpan(0, SealedFormat.HeaderSize), SealedFormat.HeaderSize, false) < SealedFormat.HeaderSize || !_context.AsSpan(0, 16).SequenceEqual(SealedFormat.Magic))
            throw new RagException("backup_not_recognised");
        var iterations = BinaryPrimitives.ReadInt32BigEndian(_context.AsSpan(32));
        if (iterations is < 1 or > SealedFormat.MaxIterations) throw new RagException("backup_damaged");
        _aes = SealedFormat.Key(password, _context.AsSpan(16, SealedFormat.SaltSize), iterations);
        Open(); // so that a wrong password is noticed at once
    }

    public override int Read(Span<byte> buffer)
    {
        while (_used == _size && !_ended) Open();
        var take = Math.Min(buffer.Length, _size - _used);
        _plain.AsSpan(_used, take).CopyTo(buffer);
        _used += take;
        return take;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <summary>Reads to the end, so that every block is checked.</summary>
    public void Finish()
    {
        while (!_ended) Open();
        if (_input.ReadByte() != -1) throw new RagException("backup_damaged");
    }

    private void Open()
    {
        var first = _block == 0;
        Span<byte> length = stackalloc byte[4];
        if (_input.ReadAtLeast(length, 4, false) < 4) throw new RagException("backup_damaged"); // cut off
        var size = BinaryPrimitives.ReadInt32BigEndian(length);
        if (size is < 0 or > SealedFormat.BlockSize) throw new RagException("backup_damaged");
        if (_input.ReadAtLeast(_sealed.AsSpan(0, size + SealedFormat.TagSize), size + SealedFormat.TagSize, false) < size + SealedFormat.TagSize) throw new RagException("backup_damaged");
        Span<byte> nonce = stackalloc byte[12];
        SealedFormat.Nonce(nonce, _block++);
        // Only the last block may be shorter, but it can also be full, so both marks are tried.
        if (!(size == SealedFormat.BlockSize && Try(nonce, size, last: false)))
        {
            if (!Try(nonce, size, last: true)) throw new RagException(first ? "backup_password_wrong" : "backup_damaged");
            _ended = true;
        }
        (_size, _used) = (size, 0);
    }

    private bool Try(ReadOnlySpan<byte> nonce, int size, bool last)
    {
        _context[^1] = last ? (byte)1 : (byte)0;
        try { _aes.Decrypt(nonce, _sealed.AsSpan(0, size), _sealed.AsSpan(size, SealedFormat.TagSize), _plain.AsSpan(0, size), _context); return true; }
        catch (AuthenticationTagMismatchException) { return false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _aes.Dispose(); CryptographicOperations.ZeroMemory(_plain); }
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
