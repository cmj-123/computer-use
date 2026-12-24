using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    internal sealed class MemoryEntry
    {
        internal string Id = "", Text = "", Kind = "preference", Scope = "";
        internal DateTime CreatedAtUtc, UpdatedAtUtc;

        internal MemoryEntry Copy()
        {
            return new MemoryEntry { Id = Id, Text = Text, Kind = Kind, Scope = Scope, CreatedAtUtc = CreatedAtUtc, UpdatedAtUtc = UpdatedAtUtc };
        }
    }

    // Persistent user-level preferences/habits (not task-local state). Stored
    // as a small JSON file under the current Windows profile. New user
    // instructions always take precedence over old entries in prompts, and
    // entries can be corrected, updated, forgotten or cleared by the user.
    internal sealed class UserMemory
    {
        internal const int MaxEntries = 80;
        internal const int MaxTextLength = 240;
        const int MaxScopeLength = 48;
        readonly object sync = new object();
        readonly string file;
        readonly List<MemoryEntry> entries = new List<MemoryEntry>();
        int nextId = 1;
        bool loaded;

        internal static string DefaultPath
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("COMPUTERUSE_MEMORY_FILE");
                if (!String.IsNullOrWhiteSpace(custom)) return custom.Trim();
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (String.IsNullOrEmpty(root)) root = Path.GetTempPath();
                return Path.Combine(root, "ComputerUse", "memory.json");
            }
        }

        internal UserMemory(string path = null)
        {
            file = String.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        }

        internal string FilePath { get { return file; } }
        internal int Count { get { lock (sync) { EnsureLoaded(); return entries.Count; } } }

        static readonly Regex Sensitive = new Regex(
            @"(?:密码|口令|验证码|短信码|银行卡|信用卡|身份证|护照号|cvv|api[\s_-]?key|secret|token|bearer\s|sk-[a-z0-9]{8,}|password\s*[:：=]|passwd|pin\s*[:：]|密钥|私钥|助记词)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool IsSensitive(string text)
        {
            return !String.IsNullOrEmpty(text) && Sensitive.IsMatch(text);
        }

        static string NormalizeText(string text)
        {
            if (text == null) return "";
            return Regex.Replace(text.Trim(), @"\s+", " ").Trim().TrimEnd('。');
        }

        static string NormalizeKind(string kind)
        {
            string value = (kind ?? "").Trim().ToLowerInvariant();
            switch (value)
            {
                case "habit": case "习惯": return "habit";
                case "fact": case "事实": case "约定": return "fact";
                case "procedure": case "流程": case "方法": return "procedure";
                case "preference": case "偏好": case "喜好": case "要求": return "preference";
                default: return "preference";
            }
        }

        internal static string KindLabel(string kind)
        {
            switch (kind)
            {
                case "habit": return "习惯";
                case "fact": return "事实";
                case "procedure": return "流程";
                default: return "偏好";
            }
        }

        void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            entries.Clear();
            nextId = 1;
            try
            {
                if (String.IsNullOrWhiteSpace(file) || !File.Exists(file)) return;
                var map = Json.Object(File.ReadAllText(file, Encoding.UTF8));
                var list = Json.Get(map, "entries") as List<object>;
                if (list == null) return;
                foreach (object raw in list)
                {
                    var obj = raw as Dictionary<string, object>;
                    if (obj == null) continue;
                    string id = (Json.Get(obj, "id") as string ?? "").Trim();
                    string text = NormalizeText(Json.Get(obj, "text") as string ?? "");
                    if (id.Length == 0 || text.Length == 0 || text.Length > MaxTextLength || IsSensitive(text)) continue;
                    if (entries.Exists(delegate(MemoryEntry e) { return e.Id == id; })) continue;
                    string scope = (Json.Get(obj, "scope") as string ?? "").Trim();
                    DateTime created, updated;
                    if (!DateTime.TryParse(Json.Get(obj, "created") as string, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out created))
                        created = DateTime.UtcNow;
                    if (!DateTime.TryParse(Json.Get(obj, "updated") as string, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out updated))
                        updated = created;
                    entries.Add(new MemoryEntry
                    {
                        Id = id, Text = text, Kind = NormalizeKind(Json.Get(obj, "kind") as string),
                        Scope = scope.Length > MaxScopeLength ? scope.Substring(0, MaxScopeLength) : scope,
                        CreatedAtUtc = created, UpdatedAtUtc = updated
                    });
                    int number;
                    if (id.StartsWith("m", StringComparison.OrdinalIgnoreCase) && Int32.TryParse(id.Substring(1), out number) && number >= nextId)
                        nextId = number + 1;
                }
            }
            catch (Exception)
            {
                // A damaged memory file should not break task execution.
                entries.Clear();
            }
        }

        void Save()
        {
            var items = new List<object>();
            foreach (MemoryEntry e in entries)
                items.Add(new Dictionary<string, object>
                {
                    {"id", e.Id}, {"text", e.Text}, {"kind", e.Kind}, {"scope", e.Scope},
                    {"created", e.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture)},
                    {"updated", e.UpdatedAtUtc.ToString("o", CultureInfo.InvariantCulture)}
                });
            string json = Json.Encode(new Dictionary<string, object> { {"version", 1}, {"entries", items} });
            string directory = Path.GetDirectoryName(file);
            if (!String.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temp = file + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            try
            {
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            catch (Exception)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
                throw;
            }
        }

        static string NormalizeId(string id)
        {
            string value = (id ?? "").Trim().Trim('[', ']', '#').Trim();
            if (value.Length == 0) return "";
            if (Char.IsDigit(value[0])) value = "m" + value;
            return value.ToLowerInvariant();
        }

        internal MemoryEntry Add(string text, string kind = "preference", string scope = "")
        {
            bool replaced;
            return Add(text, kind, scope, false, out replaced);
        }

        internal MemoryEntry Add(string text, string kind, string scope, bool replaceMostRelevant, out bool replaced)
        {
            lock (sync)
            {
                EnsureLoaded();
                replaced = false;
                string value = NormalizeText(text);
                if (value.Length == 0) throw new UserError("记忆内容不能为空。");
                if (value.Length > MaxTextLength) throw new UserError("长期记忆每条最多 " + MaxTextLength + " 字，请精简。");
                if (IsSensitive(value)) throw new UserError("密码、密钥、验证码、证件或银行卡等敏感信息不会写入长期记忆。");
                string normalizedKind = NormalizeKind(kind);
                string normalizedScope = (scope ?? "").Trim();
                if (normalizedScope.Length > MaxScopeLength) normalizedScope = normalizedScope.Substring(0, MaxScopeLength);
                var now = DateTime.UtcNow;

                // Exact duplicate: refresh the timestamp, never add a second copy.
                for (int i = 0; i < entries.Count; i++)
                {
                    if (String.Equals(entries[i].Text, value, StringComparison.OrdinalIgnoreCase))
                    {
                        entries[i].UpdatedAtUtc = now;
                        if (normalizedKind != "preference") entries[i].Kind = normalizedKind;
                        if (normalizedScope.Length > 0) entries[i].Scope = normalizedScope;
                        Save();
                        return entries[i].Copy();
                    }
                }

                MemoryEntry target = null;
                if (replaceMostRelevant && (normalizedKind == "preference" || normalizedKind == "habit"))
                {
                    double best = -1;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (entries[i].Kind != "preference" && entries[i].Kind != "habit") continue;
                        if (entries[i].Scope.Length > 0 && normalizedScope.Length > 0 &&
                            !String.Equals(entries[i].Scope, normalizedScope, StringComparison.OrdinalIgnoreCase)) continue;
                        double score = Similarity(entries[i].Text, value);
                        if (score > best) { best = score; target = entries[i]; }
                    }
                }
                else if (normalizedKind == "preference" || normalizedKind == "habit")
                {
                    double best = 0;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (entries[i].Kind != "preference" && entries[i].Kind != "habit") continue;
                        double score = Similarity(entries[i].Text, value);
                        if (score >= 0.55 && score > best) { best = score; target = entries[i]; }
                    }
                }
                if (target != null)
                {
                    target.Text = value;
                    target.Kind = normalizedKind;
                    target.Scope = normalizedScope;
                    target.UpdatedAtUtc = now;
                    replaced = true;
                    Save();
                    return target.Copy();
                }
                var entry = new MemoryEntry
                {
                    Id = "m" + (nextId++), Text = value, Kind = normalizedKind, Scope = normalizedScope,
                    CreatedAtUtc = now, UpdatedAtUtc = now
                };
                entries.Add(entry);
                while (entries.Count > MaxEntries)
                {
                    int oldest = 0;
                    for (int i = 1; i < entries.Count; i++)
                        if (entries[i].UpdatedAtUtc < entries[oldest].UpdatedAtUtc) oldest = i;
                    entries.RemoveAt(oldest);
                }
                Save();
                return entry.Copy();
            }
        }

        internal bool Update(string id, string text)
        {
            lock (sync)
            {
                EnsureLoaded();
                string key = NormalizeId(id);
                MemoryEntry entry = entries.Find(delegate(MemoryEntry e) { return String.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase); });
                if (entry == null) return false;
                string value = NormalizeText(text);
                if (value.Length == 0) throw new UserError("记忆内容不能为空。");
                if (value.Length > MaxTextLength) throw new UserError("长期记忆每条最多 " + MaxTextLength + " 字，请精简。");
                if (IsSensitive(value)) throw new UserError("密码、密钥、验证码、证件或银行卡等敏感信息不会写入长期记忆。");
                entry.Text = value;
                entry.UpdatedAtUtc = DateTime.UtcNow;
                Save();
                return true;
            }
        }

        internal bool Remove(string id)
        {
            lock (sync)
            {
                EnsureLoaded();
                string key = NormalizeId(id);
                int index = entries.FindIndex(delegate(MemoryEntry e) { return String.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase); });
                if (index < 0) return false;
                entries.RemoveAt(index);
                Save();
                return true;
            }
        }

        internal int RemoveMatching(string query)
        {
            lock (sync)
            {
                EnsureLoaded();
                string key = NormalizeId(query);
                if (key.Length > 0)
                {
                    int byId = entries.RemoveAll(delegate(MemoryEntry e) { return String.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase); });
                    if (byId > 0) { Save(); return byId; }
                }
                string needle = (query ?? "").Trim();
                if (needle.Length == 0) return 0;
                int removed = entries.RemoveAll(delegate(MemoryEntry e)
                {
                    return e.Text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                           e.Scope.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
                });
                if (removed > 0) Save();
                return removed;
            }
        }

        internal int Clear()
        {
            lock (sync)
            {
                EnsureLoaded();
                int count = entries.Count;
                entries.Clear();
                if (count > 0) Save();
                return count;
            }
        }

        internal IList<MemoryEntry> List()
        {
            lock (sync)
            {
                EnsureLoaded();
                return entries.Select(delegate(MemoryEntry e) { return e.Copy(); }).ToList();
            }
        }

        // Relevant entries for one planning round. Global preferences are
        // always available (bounded); scoped habits/facts only appear when
        // the current goal/window shares tokens with them.
        internal IList<MemoryEntry> Retrieve(string context, int limit = 5)
        {
            lock (sync)
            {
                EnsureLoaded();
                if (entries.Count == 0 || limit <= 0) return new List<MemoryEntry>();
                var contextTokens = Tokens(context);
                var scored = new List<KeyValuePair<double, MemoryEntry>>();
                DateTime now = DateTime.UtcNow;
                foreach (MemoryEntry entry in entries)
                {
                    int overlap = 0;
                    foreach (string token in Tokens(entry.Text + " " + entry.Scope))
                        if (contextTokens.Contains(token)) overlap++;
                    bool globalPreference = entry.Kind == "preference" && entry.Scope.Length == 0;
                    double score = globalPreference ? 0.7 : 0;
                    if (overlap > 0) score += 0.18 * Math.Min(overlap, 8);
                    if (entry.Scope.Length > 0 && !String.IsNullOrEmpty(context) &&
                        context.IndexOf(entry.Scope, StringComparison.OrdinalIgnoreCase) >= 0) score += 1.2;
                    if (score <= 0) continue;
                    score += 0.0001 * Math.Max(0, 30 - (now - entry.UpdatedAtUtc).TotalDays);
                    scored.Add(new KeyValuePair<double, MemoryEntry>(score, entry));
                }
                return scored.OrderByDescending(pair => pair.Key)
                    .ThenByDescending(pair => pair.Value.UpdatedAtUtc)
                    .Take(limit).Select(pair => pair.Value.Copy()).ToList();
            }
        }

        // Prompt block injected into every planning round. The precedence
        // sentence is structural: current instructions always win over old
        // preferences, so conflicting history cannot override the user.
        internal string ForPrompt(string context, int limit = 5)
        {
            IList<MemoryEntry> picked = Retrieve(context, limit);
            if (picked.Count == 0) return "";
            var text = new StringBuilder("用户长期记忆（仅作参考；用户本轮最新指令、补充或改口优先于这些旧记忆，冲突时为最新指令为准，必要时说明已按新要求调整）：");
            foreach (MemoryEntry entry in picked)
            {
                string body = entry.Text.Length > 140 ? entry.Text.Substring(0, 140) + "…" : entry.Text;
                text.Append("\n- [").Append(KindLabel(entry.Kind)).Append("] ").Append(body);
                if (entry.Scope.Length > 0) text.Append("（范围：").Append(entry.Scope).Append("）");
                if (text.Length > 760) break;
            }
            return text.ToString();
        }

        internal string Describe()
        {
            lock (sync)
            {
                EnsureLoaded();
                if (entries.Count == 0) return "当前还没有保存任何长期记忆。";
                var text = new StringBuilder();
                foreach (MemoryEntry e in entries.OrderBy(delegate(MemoryEntry x) { return x.CreatedAtUtc; }))
                {
                    if (text.Length > 0) text.Append('\n');
                    text.Append('[').Append(e.Id).Append("] ").Append(KindLabel(e.Kind)).Append(" · ").Append(e.Text);
                    if (e.Scope.Length > 0) text.Append("（").Append(e.Scope).Append("）");
                }
                return text.ToString();
            }
        }

        internal static double Similarity(string a, string b)
        {
            string left = Normalize(a), right = Normalize(b);
            if (left.Length == 0 || right.Length == 0) return 0;
            var counts = new Dictionary<char, int>();
            foreach (char c in left) { int n; counts.TryGetValue(c, out n); counts[c] = n + 1; }
            int common = 0;
            foreach (char c in right)
            {
                int n;
                if (counts.TryGetValue(c, out n) && n > 0) { common++; counts[c] = n - 1; }
            }
            return 2.0 * common / (left.Length + right.Length);
        }

        static string Normalize(string value)
        {
            var text = new StringBuilder();
            foreach (char c in (value ?? "").ToLowerInvariant())
                if (Char.IsLetterOrDigit(c)) text.Append(c);
            return text.ToString();
        }

        static HashSet<string> Tokens(string text)
        {
            var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (String.IsNullOrEmpty(text)) return tokens;
            foreach (Match match in Regex.Matches(text.ToLowerInvariant(), @"[a-z0-9_]{2,}|[\u4e00-\u9fff]+"))
            {
                string value = match.Value;
                bool cjk = value[0] >= '\u4e00' && value[0] <= '\u9fff';
                if (!cjk) { if (value.Length >= 2) tokens.Add(value); continue; }
                if (value.Length <= 4) tokens.Add(value);
                for (int i = 0; i + 1 < value.Length; i++) tokens.Add(value.Substring(i, 2));
            }
            return tokens;
        }
    }
}
