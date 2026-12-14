using System;
using System.Text;

namespace bearlp
{
    /// <summary>QR Model 2, byte mode, error correction M, versions 1 through 40.
    /// Encode returns [row, column] without the four-module quiet zone. ASCII
    /// uses the default character set. Other text includes UTF-8 ECI 26.</summary>
    public static class QrCode
    {
        // ISO/IEC 18004 M-level block structure, indexed by version.
        private static readonly int[] BlockCounts = {
            0,1,1,1,2,2,4,4,4,5,5,5,8,9,9,10,10,11,13,14,16,
            17,17,18,20,21,23,25,26,28,29,31,33,35,37,38,40,43,45,47,49 };
        private static readonly int[] ParityLengths = {
            0,10,16,26,18,24,16,18,22,22,26,30,22,22,24,24,28,28,26,26,26,
            26,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28 };
        private static readonly int[] TotalCodewords = {
            0,26,44,70,100,134,172,196,242,292,346,404,466,532,581,655,733,
            815,901,991,1085,1156,1258,1364,1474,1588,1706,1828,1921,2051,
            2185,2323,2465,2611,2761,2876,3034,3196,3362,3532,3706 };

        public static bool[,] Encode(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var utf8 = new UTF8Encoding(false, true);
            int length = utf8.GetByteCount(text);
            bool eci = length != text.Length;
            for (int version = 1; version <= 40; version++)
            {
                int countBits = version < 10 ? 8 : 16;
                int capacity = TotalCodewords[version] - BlockCounts[version] * ParityLengths[version];
                int header = 4 + countBits + (eci ? 12 : 0);
                if (length > (capacity * 8 - header) / 8) continue;
                byte[] data = new byte[capacity];
                int pos = 0;
                if (eci)
                {
                    Append(data, ref pos, 7, 4);
                    Append(data, ref pos, 26, 8);
                }
                Append(data, ref pos, 4, 4);
                Append(data, ref pos, length, countBits);
                foreach (byte b in utf8.GetBytes(text)) Append(data, ref pos, b, 8);
                // Zero terminator (up to four bits), then zero to the byte boundary.
                int used = (Math.Min(pos + 4, capacity * 8) + 7) / 8;
                for (int i = used; i < data.Length; i++) data[i] = (byte)((i - used) % 2 == 0 ? 0xEC : 0x11);
                return new Symbol(version).Draw(Interleave(data, version));
            }
            throw new ArgumentException("二维码内容过长（M 级纠错，ASCII 最多 2331 字节，含非 ASCII 的 UTF-8 最多 2330 字节）。", nameof(text));
        }

        private static void Append(byte[] data, ref int pos, int value, int bits)
        {
            for (int i = bits - 1; i >= 0; i--, pos++)
                if (((value >> i) & 1) != 0) data[pos / 8] |= (byte)(128 >> (pos % 8));
        }

        private static int Multiply(int a, int b)
        {
            int result = 0;
            while (b != 0)
            {
                if ((b & 1) != 0) result ^= a;
                b >>= 1;
                a <<= 1;
                if (a >= 256) a ^= 0x11D;
            }
            return result;
        }

        private static byte[] Interleave(byte[] data, int version)
        {
            int count = BlockCounts[version], degree = ParityLengths[version];
            int[] generator = new int[degree + 1];
            generator[0] = 1;
            int root = 1;
            for (int term = 1; term <= degree; term++)
            {
                for (int i = term; i > 0; i--) generator[i] ^= Multiply(generator[i - 1], root);
                root = Multiply(root, 2);
            }
            int shortSize = data.Length / count, longBlocks = data.Length % count;
            byte[] output = new byte[TotalCodewords[version]];
            int start = 0;
            for (int block = 0; block < count; block++)
            {
                int size = shortSize + (block >= count - longBlocks ? 1 : 0);
                byte[] dividend = new byte[size + degree];
                Array.Copy(data, start, dividend, 0, size);
                for (int i = 0; i < size; i++)
                {
                    int factor = dividend[i];
                    for (int j = 1; j <= degree; j++) dividend[i + j] ^= (byte)Multiply(factor, generator[j]);
                    int offset = i == shortSize ? i * count + block - (count - longBlocks) : i * count + block;
                    output[offset] = data[start + i];
                }
                for (int j = 0; j < degree; j++) output[data.Length + j * count + block] = dividend[size + j];
                start += size;
            }
            return output;
        }

        private sealed class Symbol
        {
            private readonly int side;
            private readonly bool[,] cells, reserved;

            internal Symbol(int version)
            {
                side = version * 4 + 17;
                cells = new bool[side, side];
                reserved = new bool[side, side];
                for (int i = 0; i < side; i++)
                {
                    Set(i, 6, i % 2 == 0);
                    Set(6, i, i % 2 == 0);
                }
                Finder(3, 3);
                Finder(side - 4, 3);
                Finder(3, side - 4);
                if (version >= 2)
                {
                    int last = version / 7 + 1;
                    int step = version == 32 ? 26 : ((side - 13 + 2 * last - 1) / (2 * last)) * 2;
                    int[] centers = new int[last + 1];
                    centers[0] = 6;
                    for (int i = 1; i <= last; i++) centers[i] = side - 7 - (last - i) * step;
                    for (int row = 0; row <= last; row++)
                        for (int col = 0; col <= last; col++)
                        {
                            if ((row == 0 && (col == 0 || col == last)) || (row == last && col == 0)) continue;
                            for (int y = -2; y <= 2; y++)
                                for (int x = -2; x <= 2; x++)
                                    Set(centers[col] + x, centers[row] + y, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
                        }
                }
                if (version >= 7)
                {
                    int bits = WithBch(version, 12, 0x1F25);
                    for (int i = 0; i < 18; i++)
                    {
                        int a = side - 11 + i % 3, b = i / 3;
                        Set(a, b, Bit(bits, i));
                        Set(b, a, Bit(bits, i));
                    }
                }
                Format(0);
            }

            private void Set(int x, int y, bool dark)
            {
                reserved[y, x] = true;
                cells[y, x] = dark;
            }

            private void Finder(int cx, int cy)
            {
                for (int y = Math.Max(cy - 4, 0); y <= Math.Min(cy + 4, side - 1); y++)
                    for (int x = Math.Max(cx - 4, 0); x <= Math.Min(cx + 4, side - 1); x++)
                    {
                        int ring = Math.Max(Math.Abs(x - cx), Math.Abs(y - cy));
                        Set(x, y, ring != 2 && ring != 4);
                    }
            }

            private static bool Bit(int value, int pos) { return ((value >> pos) & 1) != 0; }

            private static int WithBch(int value, int degree, int polynomial)
            {
                int rem = value;
                for (int i = 0; i < degree; i++)
                    rem = (rem << 1) ^ (Bit(rem, degree - 1) ? polynomial : 0);
                return (value << degree) | rem;
            }

            private void Format(int mask)
            {
                int bits = WithBch(mask, 10, 0x537) ^ 0x5412; // M has format-level bits 00.
                for (int i = 0; i < 6; i++) Set(8, i, Bit(bits, i));
                Set(8, 7, Bit(bits, 6));
                Set(8, 8, Bit(bits, 7));
                Set(7, 8, Bit(bits, 8));
                for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(bits, i));
                for (int i = 0; i < 8; i++) Set(side - 1 - i, 8, Bit(bits, i));
                for (int i = 8; i < 15; i++) Set(8, side - 15 + i, Bit(bits, i));
                Set(8, side - 8, true);
            }

            internal bool[,] Draw(byte[] words)
            {
                int pos = 0;
                bool upward = true;
                for (int right = side - 1; right > 0; right -= 2)
                {
                    if (right == 6) right--;
                    for (int step = 0; step < side; step++)
                    {
                        int y = upward ? side - 1 - step : step;
                        for (int x = right; x >= right - 1; x--)
                        {
                            if (reserved[y, x]) continue;
                            cells[y, x] = pos < words.Length * 8 && Bit(words[pos / 8], 7 - pos % 8);
                            pos++;
                        }
                    }
                    upward = !upward;
                }
                bool[,] best = null;
                int minimum = int.MaxValue;
                for (int mask = 0; mask < 8; mask++)
                {
                    Format(mask);
                    var candidate = (bool[,])cells.Clone();
                    for (int y = 0; y < side; y++)
                        for (int x = 0; x < side; x++)
                            if (!reserved[y, x] && Mask(mask, x, y)) candidate[y, x] = !candidate[y, x];
                    int score = Penalty(candidate);
                    if (score < minimum) { minimum = score; best = candidate; }
                }
                return best;
            }

            private static bool Mask(int mask, int x, int y)
            {
                int product = x * y;
                switch (mask)
                {
                    case 0: return (x + y) % 2 == 0;
                    case 1: return y % 2 == 0;
                    case 2: return x % 3 == 0;
                    case 3: return (x + y) % 3 == 0;
                    case 4: return (y / 2 + x / 3) % 2 == 0;
                    case 5: return product % 2 + product % 3 == 0;
                    case 6: return (product % 2 + product % 3) % 2 == 0;
                    default: return ((x + y) % 2 + product % 3) % 2 == 0;
                }
            }

            private int Penalty(bool[,] symbol)
            {
                int score = 0, dark = 0;
                for (int row = 0; row < side; row++)
                {
                    score += LinePenalty(symbol, row, false) + LinePenalty(symbol, row, true);
                    for (int col = 0; col < side; col++)
                    {
                        bool cell = symbol[row, col];
                        if (cell) dark++;
                        if (row > 0 && col > 0 && cell == symbol[row - 1, col] &&
                            cell == symbol[row, col - 1] && cell == symbol[row - 1, col - 1]) score += 3;
                    }
                }
                int total = side * side;
                return score + 10 * (Math.Abs(20 * dark - 10 * total) / total);
            }

            private int LinePenalty(bool[,] symbol, int index, bool column)
            {
                int score = 0, run = 0, window = 0;
                bool previous = false;
                for (int i = 0; i < side; i++)
                {
                    bool value = column ? symbol[i, index] : symbol[index, i];
                    run = value == previous ? run + 1 : 1;
                    previous = value;
                    if (run == 5) score += 3;
                    if (run > 5) score++;
                    window = ((window << 1) | (value ? 1 : 0)) & 0x7FF;
                    if (i >= 10 && (window == 0x05D || window == 0x5D0)) score += 40;
                }
                return score;
            }
        }
    }
}
