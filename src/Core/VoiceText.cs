using System;
using System.Text;

namespace ComputerUse
{
    // Fix common recognizer output quirks before commands are matched:
    // Chinese recognizers often insert spaces between Han characters and
    // emit full-width digits/letters, which broke prefix commands such as
    // “排队” or “改成”.
    internal static class VoiceText
    {
        internal static string Normalize(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            string raw = text.Trim();
            var builder = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\u3000' || c == '\t' || c == '\r' || c == '\n') c = ' ';
                if (c >= '０' && c <= '９') c = (char)('0' + (c - '０'));
                else if (c >= 'Ａ' && c <= 'Ｚ') c = (char)('A' + (c - 'Ａ'));
                else if (c >= 'ａ' && c <= 'ｚ') c = (char)('a' + (c - 'ａ'));
                if (c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF') continue;
                if (c == ' ')
                {
                    if (builder.Length == 0 || builder[builder.Length - 1] == ' ') continue;
                    bool previousHan = IsTight(builder[builder.Length - 1]);
                    int next = i + 1;
                    while (next < raw.Length && (raw[next] == ' ' || raw[next] == '\u3000')) next++;
                    if (next >= raw.Length) continue;
                    char following = raw[next];
                    if (following >= '０' && following <= '９') following = (char)('0' + (following - '０'));
                    else if (following >= 'Ａ' && following <= 'Ｚ') following = (char)('A' + (following - 'Ａ'));
                    else if (following >= 'ａ' && following <= 'ｚ') following = (char)('a' + (following - 'ａ'));
                    if (previousHan && IsTight(following)) continue;
                    builder.Append(' ');
                    continue;
                }
                builder.Append(c);
            }
            string value = builder.ToString().Trim();
            value = value.TrimEnd('。', '，', '！', '？', '.', '!', '?', '、');
            return value.Trim();
        }

        static bool IsHan(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF);
        }

        // Han characters and CJK punctuation stick together; spaces between
        // them are recognizer artifacts, not word separators.
        static bool IsTight(char c)
        {
            return IsHan(c) || (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF01 && c <= 0xFF0F) || (c >= 0xFF1A && c <= 0xFF20);
        }
    }
}
