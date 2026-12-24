using System;
using System.Text.RegularExpressions;

namespace ComputerUse
{
    // User-facing natural commands for the persistent preference store. These
    // are local management commands (explicit read/write/correct/forget), not
    // task-shape rules: ordinary task wording is never interpreted here.
    internal static class MemoryCommands
    {
        const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        static readonly Regex View = new Regex(
            @"^(?:(?:请|帮我)?(?:查看|列出|显示|看看|打开|展示)(?:一下)?(?:我的)?(?:所有)?(?:长期)?(?:记忆|偏好|习惯)(?:列表|内容|记录)?|(?:我的)?(?:长期)?(?:记忆|偏好|习惯)(?:列表|有哪些|内容)?|(?:show|list|view)\s+(?:my\s+)?(?:memory|memories|preferences))$", Opt);

        static readonly Regex Clear = new Regex(
            @"^(?:(?:请|帮我)?(?:清空|清除|删除|删掉|移除|忘掉|忘光)(?:所有|全部|我的)?(?:长期)?(?:记忆|偏好|习惯)(?:数据|记录|内容)?|(?:clear|wipe|forget)\s+(?:all\s+)?(?:memory|memories|preferences))$", Opt);

        static readonly Regex Update = new Regex(
            @"^(?:请|帮我)?(?:修改|更新|纠正)\s*(?:记忆|偏好)\s*(?:\[|#)?(?<id>[A-Za-z]?\d+)\]?\s*[：:，,\s]+\s*(?<text>.+)$", Opt);

        static readonly Regex RememberColon = new Regex(
            @"^(?:请|帮我)?(?:记住|记一下|记下)(?:一下)?(?:我的)?(?:长期)?(?:偏好|习惯|要求|约定)?\s*[：:]\s*(?<text>.+)$", Opt);

        static readonly Regex RememberMy = new Regex(
            @"^(?:请|帮我)?记住(?:我的)?(?:偏好|习惯|要求|约定)\s*[：:，,\s]*(?<text>.+)$", Opt);

        static readonly Regex HabitIs = new Regex(
            @"^(?:我的)?(?:偏好|习惯)(?:是|为)?\s*[：:，,\s]\s*(?<text>.+)$", Opt);

        static readonly Regex Future = new Regex(
            @"^(?:(?:不对|错了|说错了)[，,\s]*)?(?:以后|今后|从现在起)(?:都|请|尽量|一律|每次|始终|务必|也)*\s*(?<text>.+)$", Opt);

        static readonly Regex Forget = new Regex(
            @"^(?:请|帮我)?(?:忘记|忘掉|删除|移除|删掉|清除)\s*(?:(?:关于|有关|这条|那条|我的|所有|全部)\s*)*(?:记忆|偏好|习惯)?\s*(?:(?:关于|有关)\s*)?(?<q>.*)$", Opt);

        static readonly Regex RememberEnglish = new Regex(
            @"^(?:please\s+)?remember(?:\s+that)?[:\s]+(?<text>.+)$", Opt);

        static readonly string[] IgnoreMemoryTargets = { "再说", "再说吧", "以后", "下次" };

        internal static bool TryHandle(string text, UserMemory memory, out string reply)
        {
            reply = "";
            if (memory == null || String.IsNullOrWhiteSpace(text)) return false;
            string value = text.Trim();
            string bare = value.TrimEnd('。', '，', '！', '.', '!', '?', '？', ',');
            if (bare.Length == 0) return false;

            if (View.IsMatch(bare))
            {
                reply = memory.Describe();
                return true;
            }
            if (Clear.IsMatch(bare))
            {
                int cleared;
                try { cleared = memory.Clear(); }
                catch (Exception error) { reply = "清空长期记忆失败：" + error.Message; return true; }
                reply = cleared > 0 ? "已清空 " + cleared + " 条长期记忆。" : "当前没有长期记忆。";
                return true;
            }

            Match update = Update.Match(value);
            if (update.Success)
            {
                string id = update.Groups["id"].Value;
                string body = Normalize(update.Groups["text"].Value);
                try
                {
                    if (memory.Update(id, body)) reply = "已更新记忆 [" + NormalizeId(id) + "]：" + body;
                    else reply = "没有找到记忆 [" + id + "]，可先说“查看记忆”确认编号。";
                }
                catch (UserError error) { reply = error.Message; }
                catch (Exception error) { reply = "保存记忆失败：" + error.Message; }
                return true;
            }

            Match remember = RememberColon.Match(value);
            if (!remember.Success) remember = RememberMy.Match(value);
            if (!remember.Success) remember = RememberEnglish.Match(value);
            if (remember.Success)
                return Write(memory, remember.Groups["text"].Value, false, out reply);

            Match habit = HabitIs.Match(value);
            if (habit.Success)
                return Write(memory, habit.Groups["text"].Value, false, out reply);

            Match future = Future.Match(value);
            if (future.Success)
            {
                string raw = Normalize(future.Groups["text"].Value);
                if (raw.Length == 0 || Array.IndexOf(IgnoreMemoryTargets, raw) >= 0) return false;
                // "以后改为…/改成…/改用…/换成…" corrects the most relevant
                // existing preference instead of piling up contradictions.
                bool correction = Regex.IsMatch(value, "^(?:不对|错了|说错了)", Opt);
                Match verb = Regex.Match(raw, @"^(?:改为|改成|改用|换成)\s*(.+)$", Opt);
                if (verb.Success) { correction = true; raw = verb.Groups[1].Value.Trim(); }
                if (raw.Length < 2) return false;
                return Write(memory, raw, correction, out reply);
            }

            Match forget = Forget.Match(bare);
            if (forget.Success && Regex.IsMatch(bare, @"忘记|忘掉|删除|移除|删掉|清除|forget|remove|delete", Opt))
            {
                // Only treat delete as a memory command when it mentions
                // memory/preference or uses forget/忘掉 without an obvious
                // system-object noun. Otherwise leave it to the task planner.
                bool explicitMemory = Regex.IsMatch(bare, @"记忆|偏好|习惯|memory|store", Opt);
                if (!explicitMemory) return false;
                string query = (forget.Groups["q"].Value ?? "").Trim();
                query = Regex.Replace(query, @"^(?:关于|有关|我的|所有|全部|这条|那条)\s*", "");
                query = Regex.Replace(query, @"\s*(?:相关)?的?(?:记忆|偏好|习惯|记录|内容|条目)\s*$", "");
                query = query.Trim();
                try
                {
                    if (query.Length == 0)
                    {
                        int cleared = memory.Clear();
                        reply = cleared > 0 ? "已清空 " + cleared + " 条长期记忆。" : "当前没有长期记忆。";
                        return true;
                    }
                    int removed = memory.RemoveMatching(query);
                    reply = removed > 0 ? "已忘记 " + removed + " 条与“" + query + "”相关的长期记忆。" : "没有找到与“" + query + "”相关的长期记忆。";
                }
                catch (Exception error) { reply = "删除记忆失败：" + error.Message; }
                return true;
            }
            return false;
        }

        static bool Write(UserMemory memory, string raw, bool correctMostRelevant, out string reply)
        {
            string body = Normalize(raw);
            if (body.Length == 0) { reply = ""; return false; }
            try
            {
                bool replaced;
                MemoryEntry entry = memory.Add(body, "preference", "", correctMostRelevant, out replaced);
                reply = (replaced ? "已更新记忆 [" : "已记住偏好 [") + entry.Id + "]：" + entry.Text;
            }
            catch (UserError error) { reply = error.Message; }
            catch (Exception error) { reply = "保存记忆失败：" + error.Message; }
            return true;
        }

        static string Normalize(string text)
        {
            if (text == null) return "";
            return Regex.Replace(text.Trim(), @"\s+", " ").Trim().TrimEnd('。');
        }

        static string NormalizeId(string id)
        {
            string value = (id ?? "").Trim().Trim('[', ']', '#').Trim().ToLowerInvariant();
            if (value.Length > 0 && Char.IsDigit(value[0])) value = "m" + value;
            return value;
        }
    }
}
