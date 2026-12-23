using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace ComputerUse
{
    // Treat model output as data. No type hints, duplicate fields or lenient conversions.
    internal sealed class Json
    {
        readonly string source;
        int at;
        Json(string input) { source = input; }

        public static string Encode(object value)
        {
            return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Serialize(value);
        }

        public static Dictionary<string, object> Object(string input)
        {
            if (String.IsNullOrWhiteSpace(input) || input.Length > 512 * 1024) throw Invalid();
            var reader = new Json(input);
            object result = reader.Value(0);
            reader.Space();
            if (reader.at != input.Length) throw Invalid();
            return Map(result);
        }

        public static Dictionary<string, object> Map(object item)
        {
            var map = item as Dictionary<string, object>;
            if (map == null) throw Invalid();
            return map;
        }

        public static object Get(Dictionary<string, object> map, string field)
        {
            object item;
            return map.TryGetValue(field, out item) ? item : null;
        }

        static FormatException Invalid() { return new FormatException("JSON 格式无效或字段重复。"); }

        void Space()
        {
            while (at < source.Length && " \t\r\n".IndexOf(source[at]) >= 0) at++;
        }

        bool Eat(char c)
        {
            if (at == source.Length || source[at] != c) return false;
            at++;
            return true;
        }

        object Value(int depth)
        {
            Space();
            if (depth > 24 || at >= source.Length) throw Invalid();
            if (source[at] == '"') return ReadString();
            if (Eat('{'))
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                Space();
                if (Eat('}')) return map;
                do
                {
                    Space();
                    string key = ReadString();
                    Space();
                    if (!Eat(':') || map.ContainsKey(key)) throw Invalid();
                    map.Add(key, Value(depth + 1));
                    Space();
                } while (Eat(','));
                if (!Eat('}')) throw Invalid();
                return map;
            }
            if (Eat('['))
            {
                var list = new List<object>();
                Space();
                if (Eat(']')) return list;
                do
                {
                    list.Add(Value(depth + 1));
                    Space();
                } while (Eat(','));
                if (!Eat(']')) throw Invalid();
                return list;
            }
            switch (source[at])
            {
                case 't': Match("true"); return true;
                case 'f': Match("false"); return false;
                case 'n': Match("null"); return null;
            }
            int start = at;
            Eat('-');
            if (!Eat('0')) Digits();
            if (Eat('.')) Digits();
            if (Eat('e') || Eat('E'))
            {
                if (!Eat('-')) Eat('+');
                Digits();
            }
            string token = source.Substring(start, at - start);
            int integer;
            if (Int32.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out integer))
                return integer;
            double number;
            if (!Double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
                || Double.IsInfinity(number)) throw Invalid();
            return number;
        }

        void Digits()
        {
            int start = at;
            while (at < source.Length && source[at] >= '0' && source[at] <= '9') at++;
            if (start == at) throw Invalid();
        }

        void Match(string literal)
        {
            if (source.Length - at < literal.Length ||
                String.CompareOrdinal(source, at, literal, 0, literal.Length) != 0) throw Invalid();
            at += literal.Length;
        }

        string ReadString()
        {
            if (!Eat('"')) throw Invalid();
            var value = new StringBuilder();
            while (at < source.Length)
            {
                char c = source[at++];
                if (c == '"')
                {
                    string result = value.ToString();
                    for (int i = 0; i < result.Length; i++)
                        if (Char.IsSurrogate(result[i]) && !Char.IsSurrogatePair(result, i++)) throw Invalid();
                    return result;
                }
                if (c < ' ') throw Invalid();
                if (c != '\\') { value.Append(c); continue; }
                if (at >= source.Length) throw Invalid();
                char code = source[at++];
                if (code == 'u')
                {
                    ushort hex;
                    if (source.Length - at < 4 ||
                        !UInt16.TryParse(source.Substring(at, 4), NumberStyles.AllowHexSpecifier,
                                         CultureInfo.InvariantCulture, out hex)) throw Invalid();
                    at += 4;
                    value.Append((char)hex);
                }
                else
                {
                    int index = "\"\\/bfnrt".IndexOf(code);
                    if (index < 0) throw Invalid();
                    value.Append("\"\\/\b\f\n\r\t"[index]);
                }
            }
            throw Invalid();
        }
    }
}
