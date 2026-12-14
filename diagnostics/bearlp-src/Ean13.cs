using System;
using System.Text;

namespace bearlp
{
    internal static class Ean13
    {
        internal const string DefaultSample = "4006381333931";

        private static readonly string[] OddPatterns = {
            "0001101", "0011001", "0010011", "0111101", "0100011",
            "0110001", "0101111", "0111011", "0110111", "0001011"
        };

        // 首位数字由左半区六位的奇偶编码组合表示。
        private static readonly string[] LeftParity = {
            "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG",
            "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"
        };

        internal static string Normalize(string value)
        {
            if (value == null || (value.Length != 12 && value.Length != 13))
                throw new ArgumentException("EAN-13 需要 12 位或 13 位数字。");
            int sum = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char digit = value[i];
                if (digit < '0' || digit > '9')
                    throw new ArgumentException("EAN-13 只接受数字 0～9。");
                if (i < 12) sum += (digit - '0') * (i % 2 == 0 ? 1 : 3);
            }
            char check = (char)('0' + (10 - sum % 10) % 10);
            if (value.Length == 12) return value + check;
            if (value[12] != check) throw new ArgumentException("EAN-13 校验位错误，应为 " + check + "。");
            return value;
        }

        internal static string FormatCaption(string value)
        {
            string digits = Normalize(value);
            return digits.Substring(0, 1) + " " + digits.Substring(1, 6) + " " + digits.Substring(7, 6);
        }

        internal static string Encode(string value)
        {
            string digits = Normalize(value);
            string parity = LeftParity[digits[0] - '0'];
            var modules = new StringBuilder(95).Append("101");
            for (int i = 1; i <= 6; i++)
            {
                string odd = OddPatterns[digits[i] - '0'];
                if (parity[i - 1] == 'L') modules.Append(odd);
                else
                    for (int j = odd.Length - 1; j >= 0; j--) modules.Append(Invert(odd[j]));
            }
            modules.Append("01010");
            for (int i = 7; i < digits.Length; i++)
                foreach (char bit in OddPatterns[digits[i] - '0']) modules.Append(Invert(bit));
            return modules.Append("101").ToString();
        }

        private static char Invert(char bit) => bit == '0' ? '1' : '0';
    }
}
