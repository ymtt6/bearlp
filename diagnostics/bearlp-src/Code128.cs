using System;
using System.Collections.Generic;
using System.Text;

namespace bearlp
{
    /// <summary>
    /// Code 128 编码器（B/C 码集自动切换，含校验位与停止符）。
    /// 输出为模块串：'1' = 黑条，'0' = 空白。1 个模块 = 1 个最窄条宽（X 尺寸）。
    /// 不依赖任何第三方条码库，保证每根条的宽度可精确落到打印点阵上。
    /// </summary>
    public static class Code128
    {
        // 0..106 的条空宽度序列（从条开始，条/空交替）
        private static readonly string[] Patterns =
        {
            "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213", // 0-9
            "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132", // 10-19
            "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211", // 20-29
            "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313", // 30-39
            "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331", // 40-49
            "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111", // 50-59
            "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214", // 60-69
            "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111", // 70-79
            "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141", // 80-89
            "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141", // 90-99
            "114131", "311141", "411131", "211412", "211214", "211232", "2331112"                                  // 100-106
        };

        private const int StartB = 104;
        private const int StartC = 105;
        private const int Stop = 106;
        private const int CodeB = 100;
        private const int CodeC = 99;

        public sealed class Result
        {
            /// <summary>模块串（不含静区），'1' 黑 '0' 白。</summary>
            public string Modules;
            /// <summary>符号个数（含起始符/校验符/停止符）。</summary>
            public int SymbolCount;
            /// <summary>校验位数值。</summary>
            public int CheckDigit;
            public override string ToString()
            {
                return string.Format("{0} 个符号 / {1} 个模块 / 校验位 {2}", SymbolCount, Modules.Length, CheckDigit);
            }
        }

        private static bool IsDigit(char c) { return c >= '0' && c <= '9'; }

        private static int DigitRun(string s, int start)
        {
            int i = start;
            while (i < s.Length && IsDigit(s[i])) i++;
            return i - start;
        }

        /// <summary>编码为 Code 128 模块串。</summary>
        public static Result Encode(string data)
        {
            if (string.IsNullOrEmpty(data))
                throw new ArgumentException("条码内容不能为空。");

            for (int k = 0; k < data.Length; k++)
            {
                char c = data[k];
                if (c < 32 || c > 126)
                    throw new ArgumentException("Code 128（B 码集）仅支持 ASCII 32-126 可见字符，位置 " + (k + 1) + " 的字符不合法。");
            }

            List<int> values = new List<int>();
            int i = 0;

            // 起始码集选择：开头有 >=4 位连续数字则用 C 码集（数字成对压缩，条码更短更宽）
            int leadRun = DigitRun(data, 0);
            bool startWithC = leadRun >= 4 && (leadRun % 2 == 0);
            char set = startWithC ? 'C' : 'B';
            values.Add(startWithC ? StartC : StartB);

            while (i < data.Length)
            {
                if (set == 'C')
                {
                    if (i + 1 < data.Length && IsDigit(data[i]) && IsDigit(data[i + 1]))
                    {
                        values.Add((data[i] - '0') * 10 + (data[i + 1] - '0'));
                        i += 2;
                    }
                    else
                    {
                        values.Add(CodeB);
                        set = 'B';
                    }
                }
                else
                {
                    int run = DigitRun(data, i);
                    bool lastRun = (i + run == data.Length);
                    if (run >= 6 || (run >= 4 && lastRun))
                    {
                        if (run % 2 == 1)   // 奇数位先在 B 码集里消化 1 位，剩下的成对进 C
                        {
                            values.Add(data[i] - 32);
                            i++;
                        }
                        values.Add(CodeC);
                        set = 'C';
                    }
                    else
                    {
                        values.Add(data[i] - 32);
                        i++;
                    }
                }
            }

            int checksum = values[0];
            for (int k = 1; k < values.Count; k++) checksum += values[k] * k;
            int check = checksum % 103;
            values.Add(check);
            values.Add(Stop);

            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < values.Count; k++)
            {
                string p = Patterns[values[k]];
                for (int m = 0; m < p.Length; m++)
                {
                    char bit = (m % 2 == 0) ? '1' : '0';
                    int n = p[m] - '0';
                    for (int r = 0; r < n; r++) sb.Append(bit);
                }
            }

            return new Result { Modules = sb.ToString(), SymbolCount = values.Count, CheckDigit = check };
        }
    }
}
