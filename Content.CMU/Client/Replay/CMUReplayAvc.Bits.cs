using System;
using System.IO;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayAvc
{
    // One length-prefixed NAL per access unit, shared by Matroska and ISO BMFF.
    private sealed class Writer
    {
        private byte[] _bytes = new byte[4096];
        private int _length;
        private int _zeros;
        private int _bits;
        private int _pending;

        public void Start(int header)
        {
            _length = 5;
            _bytes[4] = (byte) header;
            _bits = _pending = _zeros = 0;
        }

        public void Put(int value, int count)
        {
            _pending = (_pending << count) | value;
            _bits += count;
            while (_bits >= 8)
            {
                _bits -= 8;
                var b = (byte) (_pending >> _bits);
                if (_length + 2 > _bytes.Length)
                    Array.Resize(ref _bytes, _bytes.Length * 2);
                if (_zeros == 2 && b < 4)
                {
                    _bytes[_length++] = 3;
                    _zeros = 0;
                }
                _bytes[_length++] = b;
                _zeros = b == 0 ? _zeros + 1 : 0;
            }
        }

        public void Ue(int value)
        {
            var n = value + 1;
            var length = 0;
            for (var v = n; v > 1; v >>= 1)
                length++;
            Put(0, length);
            Put(n, length + 1);
        }

        public byte[] Finish(bool prefix = true)
        {
            Put(1, 1);
            if (_bits != 0)
                Put(0, 8 - _bits);
            var size = _length - 4;
            for (var i = 0; i < 4; i++)
                _bytes[i] = (byte) (size >> (24 - 8 * i));
            var offset = prefix ? 0 : 4;
            var result = new byte[_length - offset];
            Array.Copy(_bytes, offset, result, 0, result.Length);
            return result;
        }
    }

    private sealed class Reader
    {
        private byte[] _data = Array.Empty<byte>();
        private int _end;
        private int _position;

        public void Start(byte[] data)
        {
            if (_data.Length < data.Length)
                _data = new byte[data.Length];
            _position = _end = 0;
            var zeros = 0;
            for (var i = 5; i < data.Length; i++)
            {
                var b = data[i];
                if (zeros == 2 && b == 3)
                {
                    if (i + 1 == data.Length || data[i + 1] > 3)
                        throw new InvalidDataException();
                    zeros = 0;
                    continue;
                }
                _data[_end++] = b;
                zeros = b == 0 ? zeros + 1 : 0;
            }
            _data[_end] = _data[_end + 1] = _data[_end + 2] = 0;
            _end *= 8;
        }

        public int Peek(int length)
        {
            var i = _position >> 3;
            var window = (_data[i] << 16) | (_data[i + 1] << 8) | _data[i + 2];
            return (window >> (24 - (_position & 7) - length)) & ((1 << length) - 1);
        }

        public void Skip(int length)
        {
            if ((_position += length) > _end)
                throw new InvalidDataException();
        }

        public int Get(int length)
        {
            var value = Peek(length);
            Skip(length);
            return value;
        }

        public void Expect(int value, int length)
        {
            if (Get(length) != value)
                throw new InvalidDataException();
        }

        public int Prefix()
        {
            var n = 0;
            while (Get(1) == 0)
                if (++n > 15)
                    throw new InvalidDataException();
            return n;
        }

        public int Ue()
        {
            var zeros = Prefix();
            return (1 << zeros) - 1 + Get(zeros);
        }

        public void Finish()
        {
            Expect(1, 1);
            if (_end - _position > 7 || Get(_end - _position) != 0)
                throw new InvalidDataException();
        }
    }

    public static byte[] Configuration(int width, int height)
    {
        var mbWidth = (width + 15) / 16;
        var mbHeight = (height + 15) / 16;
        var level = mbWidth * mbHeight <= 8704 ? 42 : 52;
        var w = new Writer();
        w.Start(0x67);
        w.Put(66, 8); // Baseline, progressive 4:2:0, no frame reordering.
        w.Put(0xC0, 8);
        w.Put(level, 8);
        w.Ue(0);
        w.Ue(4); // 8-bit frame_num
        w.Ue(2); // pic_order_cnt_type
        w.Ue(1); // one reference
        w.Put(0, 1);
        w.Ue(mbWidth - 1);
        w.Ue(mbHeight - 1);
        w.Put(3, 2);
        w.Put(1, 1);
        w.Ue(0);
        w.Ue((mbWidth * 16 - width) / 2);
        w.Ue(0);
        w.Ue((mbHeight * 16 - height) / 2);
        w.Put(0, 1); // container timestamps
        var sps = w.Finish(false);

        w.Start(0x68);
        w.Ue(0);
        w.Ue(0);
        w.Put(0, 2);
        w.Ue(0);
        w.Ue(0);
        w.Ue(0);
        w.Put(0, 3);
        w.Ue(16); // pic_init_qp_minus26 = -8
        w.Ue(0);
        w.Ue(0);
        w.Put(4, 3);
        var pps = w.Finish(false);
        var result = new byte[11 + sps.Length + pps.Length];
        result[0] = 1;
        Array.Copy(sps, 1, result, 1, 3);
        result[4] = 255;
        result[5] = 225;
        result[7] = (byte) sps.Length;
        Array.Copy(sps, 0, result, 8, sps.Length);
        result[8 + sps.Length] = 1;
        result[10 + sps.Length] = (byte) pps.Length;
        Array.Copy(pps, 0, result, 11 + sps.Length, pps.Length);
        return result;
    }

    private void StartSlice(bool key)
    {
        _output.Start(key ? 0x65 : 0x41);
        _output.Ue(0);
        _output.Ue(key ? 2 : 0);
        _output.Ue(0);
        _output.Put(_frameNumber, 8);
        if (key)
            _output.Ue(_idr);
        _output.Put(0, key ? 2 : 3);
        _output.Ue(0);
        _output.Ue(1); // deblocking disabled on both sides
    }

    public static void CheckPacket(byte[] data, bool key)
    {
        if (data.Length < 7 || data.Length > CMUReplayBuffer.MaxFrame ||
            ((data[0] << 24) | (data[1] << 16) | (data[2] << 8) | data[3]) != data.Length - 4 ||
            data[4] != (key ? 0x65 : 0x41))
            throw new InvalidDataException();
    }

    private void ReadSlice(CMUReplayFrame frame)
    {
        CheckPacket(frame.Data, frame.Key);
        _input.Start(frame.Data);
        _input.Expect(frame.Key ? 23 : 7, frame.Key ? 5 : 3);
        var number = _input.Get(8);
        if (frame.Key)
        {
            if (number != 0 || _input.Ue() > 1)
                throw new InvalidDataException();
        }
        else if (number != ((_frameNumber + 1) & 255))
            throw new InvalidDataException();
        _frameNumber = number;
        _input.Expect(0, frame.Key ? 2 : 3);
        _input.Expect(10, 4);
    }
}
