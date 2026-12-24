using System;
using System.Collections.Generic;

namespace ComputerUse
{
    // Mutated only on the UI dispatcher. A cancellation never releases the next
    // task unless a replacement was explicitly requested.
    internal sealed class TaskQueue
    {
        sealed class Entry { internal string Text; internal WindowSurface Origin; }
        readonly List<Entry> pending = new List<Entry>();
        internal WindowSurface Origin { get; private set; }
        public string Active { get; private set; }
        // Separate successive tasks even when their text is identical.
        public long Generation { get; private set; }
        public string FollowUp { get; private set; }
        public int Count { get { return pending.Count; } }
        public string this[int index] { get { return pending[index].Text; } }
        public bool Running { get { return Active != null; } }
        bool replacing;

        internal void QuestionStarted() { Generation++; }

        internal void Supplement(string answer)
        {
            Active += "\n用户补充 " + answer.Trim();
            Generation++;
        }

        public bool Submit(string text, bool replace, WindowSurface origin=null)
        {
            if (String.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();
            if (!Running)
            {
                Origin=origin;
                Active = (!replace && FollowUp != null) ? FollowUp + text : text;
                if (!replace && FollowUp == "打开" && (AppLaunch.Single(text)!=null ||
                    OpenIntent.WebName(text)!=null || AppLaunch.Single(Active)==null)) Active=text;
                Generation++;
                FollowUp = null;
                return true;
            }
            if (replace)
            {
                if (replacing) pending.RemoveAt(0);
                pending.Insert(0, new Entry {Text=text,Origin=origin});
                replacing = true;
            }
            else pending.Add(new Entry {Text=text,Origin=origin});
            return false;
        }

        internal void AskAppName() { FollowUp="打开"; }

        public bool Finish(bool success, string question, bool routing = false)
        {
            if (!replacing && !String.IsNullOrWhiteSpace(question))
                FollowUp = Active + (routing ? "" : "\n助手提问（仅供参考） " + question) + "\n用户补充 ";
            Active = null;
            Origin = null;
            Generation++;
            bool advance = replacing || success;
            replacing = false;
            return advance && Next();
        }

        public bool Next()
        {
            if (Running || Count == 0) return false;
            Active = pending[0].Text;
            Origin = pending[0].Origin;
            Generation++;
            FollowUp = null;
            pending.RemoveAt(0);
            return true;
        }

        public void Remove(int index)
        {
            if (index == 0) replacing = false;
            pending.RemoveAt(index);
        }
        public void Clear() { pending.Clear(); replacing = false; }
        public void Stop() { Clear(); FollowUp = null; }
    }
}
