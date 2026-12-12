using System.Text;

namespace PassionStarMCA.Capture;

/// <summary>
/// Minimal zero-dependency Protobuf wire-format reader (supports varint, 64-bit, length-delimited, 32-bit).
/// Safely stops on malformed or truncated frames without throwing unhandled exceptions.
/// </summary>
public ref struct ProtobufWireReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _pos;

    public ProtobufWireReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _pos = 0;
    }

    public bool HasMore => _pos < _buffer.Length;

    public bool TryReadTag(out int fieldNumber, out int wireType)
    {
        fieldNumber = 0;
        wireType = 0;
        if (!TryReadVarint(out ulong tag))
            return false;

        fieldNumber = (int)(tag >> 3);
        wireType = (int)(tag & 0x07);
        return fieldNumber > 0;
    }

    public bool TryReadVarint(out ulong value)
    {
        value = 0;
        int shift = 0;
        while (_pos < _buffer.Length && shift < 64)
        {
            byte b = _buffer[_pos++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return true;
            shift += 7;
        }
        return false;
    }

    public bool TryReadBytes(out ReadOnlySpan<byte> slice)
    {
        slice = ReadOnlySpan<byte>.Empty;
        if (!TryReadVarint(out ulong length))
            return false;

        if (length > (ulong)(_buffer.Length - _pos))
        {
            _pos = _buffer.Length;
            return false;
        }

        int len = (int)length;
        slice = _buffer.Slice(_pos, len);
        _pos += len;
        return true;
    }

    public string ReadString()
    {
        if (!TryReadBytes(out var slice) || slice.IsEmpty)
            return string.Empty;
        return Encoding.UTF8.GetString(slice);
    }

    public bool SkipField(int wireType)
    {
        switch (wireType)
        {
            case 0: // Varint
                return TryReadVarint(out _);
            case 1: // 64-bit
                if (_pos + 8 > _buffer.Length) { _pos = _buffer.Length; return false; }
                _pos += 8;
                return true;
            case 2: // Length-delimited
                return TryReadBytes(out _);
            case 5: // 32-bit
                if (_pos + 4 > _buffer.Length) { _pos = _buffer.Length; return false; }
                _pos += 4;
                return true;
            default:
                _pos = _buffer.Length;
                return false;
        }
    }
}
