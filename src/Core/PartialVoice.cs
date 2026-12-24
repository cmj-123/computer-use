using System;
using System.Collections.Generic;
using System.Text;

namespace ComputerUse
{
    // Turns growing partial ASR transcripts into early committed clauses:
    // “打开记事本，然后输入你好” commits “打开记事本” as soon as the comma or
    // connector appears, while the speaker is still talking. Later clauses
    // continue from the remainder so nothing is executed twice.
    internal sealed class PartialCommitter
    {
        static readonly string[] Connectors = { "然后", "接着", "之后", "最后", "并且", "同时" };
        static readonly string[] PrefixWords = { "排队", "补充", "改成", "改为", "换成", "回答" };
        string committedCompact = "";
        int clauses;

        internal int Clauses { get { return clauses; } }
        internal string Committed { get { return committedCompact; } }

        internal string Update(string partial)
        {
            string normalized = VoiceText.Normalize(partial);
            if (normalized.Length == 0) return null;
            string rest = Tail(normalized);
            if (rest == null || rest.Length < 2) return null;
            int cut = Boundary(rest);
            if (cut < 2) return null;
            string clause = rest.Substring(0, cut).Trim();
            clause = clause.TrimEnd('，', ',', '；', ';', '。', '！', '!', '？', '?', '、');
            if (clause.Length < 2) return null;
            for (int i = 0; i < PrefixWords.Length; i++)
                if (String.Equals(clause, PrefixWords[i], StringComparison.Ordinal)) return null;
            string compact = Compact(clause);
            if (compact.Length == 0) return null;
            if (committedCompact.StartsWith(compact, StringComparison.Ordinal)) return null;
            committedCompact += compact;
            clauses++;
            return clause;
        }

        internal string Finish(string final)
        {
            string normalized = VoiceText.Normalize(final);
            if (normalized.Length == 0) return "";
            if (committedCompact.Length == 0) return normalized;
            string rest = Tail(normalized);
            if (rest == null) return ""; // revision conflicts with executed clauses: never replay them
            return rest;
        }

        string Tail(string normalized)
        {
            if (committedCompact.Length == 0) return normalized;
            var compact = new StringBuilder();
            var ends = new List<int>();
            for (int i = 0; i < normalized.Length; i++)
            {
                if (IsIgnorable(normalized[i])) continue;
                compact.Append(normalized[i]);
                ends.Add(i + 1);
            }
            string text = compact.ToString();
            int at;
            if (text.StartsWith(committedCompact, StringComparison.Ordinal)) at = 0;
            else at = text.IndexOf(committedCompact, StringComparison.Ordinal);
            if (at < 0 || at > 2) return null;
            int finish = ends[at + committedCompact.Length - 1];
            return normalized.Substring(finish).TrimStart(' ', '，', ',', '；', ';', '。', '、');
        }

        // Earliest clause boundary at or after two characters. Leading
        // connectors/punctuation belong to the next clause instead.
        static int Boundary(string text)
        {
            int best = -1;
            for (int i = 2; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '，' || c == ',' || c == '；' || c == ';' || c == '。' || c == '！' || c == '!' || c == '？' || c == '?')
                {
                    best = i;
                    break;
                }
            }
            for (int k = 0; k < Connectors.Length; k++)
            {
                int scan = 0;
                while (scan < text.Length)
                {
                    int at = text.IndexOf(Connectors[k], scan, StringComparison.Ordinal);
                    if (at < 0) break;
                    if (at >= 2 && (best < 0 || at < best)) best = at;
                    scan = at + 1;
                }
            }
            return best;
        }

        static bool IsIgnorable(char c)
        {
            return Char.IsWhiteSpace(c) || "，,；;。.！!？?、：:".IndexOf(c) >= 0;
        }

        static string Compact(string text)
        {
            var builder = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
                if (!IsIgnorable(text[i])) builder.Append(text[i]);
            return builder.ToString();
        }
    }
}
