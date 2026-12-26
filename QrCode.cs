using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;

namespace NexoPC
{
    // Gerador de QR Code (modo byte, correção nível M, versões 1 a 10 — até ~210 caracteres).
    // Feito aqui para a janela do app mostrar o código sem navegador e sem internet.
    static class QrCode
    {
        // Por versão (1..10), nível M: palavras de correção por bloco, blocos curtos, dados por bloco curto, blocos longos.
        static readonly int[,] Blocks =
        {
            { 10, 1, 16, 0 }, { 16, 1, 28, 0 }, { 26, 1, 44, 0 }, { 18, 2, 32, 0 }, { 24, 2, 43, 0 },
            { 16, 4, 27, 0 }, { 18, 4, 31, 0 }, { 22, 2, 38, 2 }, { 22, 3, 36, 2 }, { 26, 4, 43, 1 },
        };

        static readonly int[][] Align =
        {
            new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 },
            new[] { 6, 34 }, new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 },
        };

        public static bool[,] Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            for (int version = 1; version <= 10; version++)
            {
                int ec = Blocks[version - 1, 0], shortBlocks = Blocks[version - 1, 1], shortLen = Blocks[version - 1, 2], longBlocks = Blocks[version - 1, 3];
                int dataCodewords = shortBlocks * shortLen + longBlocks * (shortLen + 1);
                int countBits = version < 10 ? 8 : 16;
                if (4 + countBits + data.Length * 8 > dataCodewords * 8) continue;
                return Build(version, data, ec, shortBlocks, shortLen, longBlocks, dataCodewords, countBits);
            }
            throw new ArgumentException("Texto grande demais para o QR Code");
        }

        static bool[,] Build(int version, byte[] data, int ec, int shortBlocks, int shortLen, int longBlocks, int dataCodewords, int countBits)
        {
            // 1) Bits: modo byte (0100), tamanho, dados, terminador e preenchimento.
            var bits = new List<bool>();
            Action<int, int> put = (value, n) => { for (int i = n - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); };
            put(4, 4);
            put(data.Length, countBits);
            foreach (byte b in data) put(b, 8);
            int capacity = dataCodewords * 8;
            put(0, Math.Min(4, capacity - bits.Count));
            while (bits.Count % 8 != 0) bits.Add(false);
            for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) put(pad, 8);
            var codewords = new byte[dataCodewords];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) codewords[i >> 3] |= (byte)(0x80 >> (i & 7));

            // 2) Blocos + Reed-Solomon, intercalados.
            byte[] divisor = RsDivisor(ec);
            int total = shortBlocks + longBlocks;
            var blocks = new List<byte[]>();
            var ecc = new List<byte[]>();
            for (int i = 0, k = 0; i < total; i++)
            {
                int len = shortLen + (i < shortBlocks ? 0 : 1);
                var block = new byte[len];
                Array.Copy(codewords, k, block, 0, len);
                k += len;
                blocks.Add(block);
                ecc.Add(RsRemainder(block, divisor));
            }
            var all = new List<byte>();
            for (int i = 0; i <= shortLen; i++)
                foreach (var block in blocks) if (i < block.Length) all.Add(block[i]);
            for (int i = 0; i < ec; i++)
                foreach (var e in ecc) all.Add(e[i]);

            // 3) Matriz: padrões fixos, dados em zigue-zague e a melhor máscara.
            int size = version * 4 + 17;
            var m = new bool[size, size];
            var fixedMod = new bool[size, size];
            Action<int, int, bool> set = (x, y, dark) => { m[y, x] = dark; fixedMod[y, x] = true; };

            for (int i = 0; i < size; i++) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0); }
            foreach (var c in new[] { new Point(3, 3), new Point(size - 4, 3), new Point(3, size - 4) })
                for (int dy = -4; dy <= 4; dy++)
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        int x = c.X + dx, y = c.Y + dy;
                        if (x < 0 || y < 0 || x >= size || y >= size) continue;
                        int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        set(x, y, d != 2 && d != 4);
                    }
            int[] pos = Align[version - 1];
            for (int i = 0; i < pos.Length; i++)
                for (int j = 0; j < pos.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0)) continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            set(pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            DrawFormat(m, fixedMod, size, 0); // reserva a área (valor real vem depois)
            if (version >= 7)
            {
                int rem = version;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int vbits = version << 12 | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool dark = ((vbits >> i) & 1) != 0;
                    int a = size - 11 + i % 3, b = i / 3;
                    set(a, b, dark);
                    set(b, a, dark);
                }
            }

            int bit = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (fixedMod[y, x] || bit >= all.Count * 8) continue;
                        m[y, x] = ((all[bit >> 3] >> (7 - (bit & 7))) & 1) != 0;
                        bit++;
                    }
            }

            int bestMask = 0, bestScore = int.MaxValue;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(m, fixedMod, size, mask);
                DrawFormat(m, fixedMod, size, mask);
                int score = Penalty(m, size);
                if (score < bestScore) { bestScore = score; bestMask = mask; }
                ApplyMask(m, fixedMod, size, mask); // desfaz (XOR)
            }
            ApplyMask(m, fixedMod, size, bestMask);
            DrawFormat(m, fixedMod, size, bestMask);
            return m;
        }

        static void DrawFormat(bool[,] m, bool[,] fixedMod, int size, int mask)
        {
            int data = 0 << 3 | mask; // nível M = 00
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;
            Action<int, int, int> set = (x, y, i) => { m[y, x] = ((bits >> i) & 1) != 0; fixedMod[y, x] = true; };
            for (int i = 0; i <= 5; i++) set(8, i, i);
            set(8, 7, 6);
            set(8, 8, 7);
            set(7, 8, 8);
            for (int i = 9; i < 15; i++) set(14 - i, 8, i);
            for (int i = 0; i < 8; i++) set(size - 1 - i, 8, i);
            for (int i = 8; i < 15; i++) set(8, size - 15 + i, i);
            m[size - 8, 8] = true; // módulo escuro fixo
            fixedMod[size - 8, 8] = true;
        }

        static void ApplyMask(bool[,] m, bool[,] fixedMod, int size, int mask)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (fixedMod[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) m[y, x] = !m[y, x];
                }
        }

        // Penalidade simplificada (sequências, blocos 2x2, padrões de localização e equilíbrio).
        static int Penalty(bool[,] m, int size)
        {
            int score = 0, dark = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < size; a++)
                {
                    int run = 1;
                    for (int b = 1; b < size; b++)
                    {
                        bool cur = pass == 0 ? m[a, b] : m[b, a], prev = pass == 0 ? m[a, b - 1] : m[b - 1, a];
                        if (cur == prev) { run++; if (run == 5) score += 3; else if (run > 5) score++; }
                        else run = 1;
                    }
                    for (int b = 0; b + 6 < size; b++)
                    {
                        // 1:1:3:1:1 escuro-claro-escuro-claro-escuro
                        Func<int, bool> at = k => pass == 0 ? m[a, b + k] : m[b + k, a];
                        if (at(0) && !at(1) && at(2) && at(3) && at(4) && !at(5) && at(6)) score += 40;
                    }
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (m[y, x]) dark++;
                    if (x + 1 < size && y + 1 < size && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
                }
            int total = size * size;
            score += Math.Abs(dark * 20 - total * 10) / total * 10;
            return score;
        }

        static byte[] RsDivisor(int degree)
        {
            var result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = (byte)Mul(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Mul(root, 2);
            }
            return result;
        }

        static byte[] RsRemainder(byte[] data, byte[] divisor)
        {
            var result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= (byte)Mul(divisor[i], factor);
            }
            return result;
        }

        static int Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z;
        }

        // Desenha o código com margem (zona silenciosa) de 4 módulos, centralizado no retângulo.
        public static void Draw(Graphics g, bool[,] m, Rectangle area, Color dark, Color light)
        {
            int size = m.GetLength(0), total = size + 8;
            int cell = Math.Max(1, Math.Min(area.Width, area.Height) / total);
            int px = cell * total;
            int ox = area.X + (area.Width - px) / 2, oy = area.Y + (area.Height - px) / 2;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (var lb = new SolidBrush(light)) g.FillRectangle(lb, ox, oy, px, px);
            using (var db = new SolidBrush(dark))
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        if (m[y, x]) g.FillRectangle(db, ox + (x + 4) * cell, oy + (y + 4) * cell, cell, cell);
            g.SmoothingMode = old;
        }
    }
}
