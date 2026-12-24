using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed class IncompleteReply : UserError
    {
        public IncompleteReply(string reason) : base(reason + "，本步未执行。请重试或缩短任务。") { }
    }

    // Only the final answer may authorize input. Never concatenate reasoning or a
    // second choice, or skip a malformed event in the middle of an action.
    internal sealed class ActionReply
    {
        readonly StringBuilder content = new StringBuilder();
        bool reasoning, finished;
        public void Append(string payload, bool stream)
        {
            var root = Json.Object(payload);
            if (Json.Get(root, "error") != null) throw new UserError("模型服务返回错误，本步未执行。");
            var choices = Json.Get(root, "choices") as List<object>;
            if (stream && choices != null && choices.Count == 0) return; // usage
            if (choices == null || choices.Count != 1 || finished) throw new UserError("需要唯一的模型回复，本步未执行。");
            var choice = Json.Map(choices[0]);
            if (choice.ContainsKey("index") && !Object.Equals(Json.Get(choice, "index"), 0))
                throw new UserError("模型返回了多个候选，本步未执行。");
            var reason = Json.Get(choice, "finish_reason") as string;
            if (reason == "length") throw new IncompleteReply("动作输出达到长度限制");
            if (!String.IsNullOrEmpty(reason) && reason != "stop")
                throw new UserError("模型未正常完成回答，已停止本步。");
            finished = reason == "stop";
            var item = Json.Get(choice, stream ? "delta" : "message");
            if (item == null && finished && stream) return;
            var part = Json.Map(item);
            if (Json.Get(part, "refusal") != null || Json.Get(part, "tool_calls") != null || Json.Get(part, "function_call") != null)
                throw new UserError("模型拒绝回答或返回了未启用的工具调用，未执行。");
            if (!String.IsNullOrEmpty(Json.Get(part, "reasoning_content") as string)) reasoning = true;
            var value = Json.Get(part, "content");
            if (value == null) return;
            if (!(value is string)) throw new UserError("模型返回的 content 不是文本，未执行。");
            content.Append((string)value);
            if (content.Length > 8192) throw new UserError("动作过长，未执行。");
        }

        public async Task ReadStreamAsync(HttpResponseMessage response, CancellationToken token)
        {
            using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false), Encoding.UTF8))
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    string line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                    {
                        if (!finished) throw new IncompleteReply("模型响应流提前断开");
                        break;
                    }
                    if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                    string payload = line.Substring(5).Trim();
                    if (payload == "[DONE]") break;
                    if (payload.Length != 0) Append(payload, true);
                }
            }
        }

        public Plan Finish()
        {
            return Plan.Parse(JsonAnswer());
        }

        internal string JsonAnswer()
        {
            string answer = content.ToString();
            if (String.IsNullOrWhiteSpace(answer))
                throw new IncompleteReply(reasoning ? "模型仅返回了推理内容" : "模型返回了空白内容");
            string start = answer.TrimStart();
            // Never extract an action from prose. Ask for a fresh response
            // only when there is no action object at all. A malformed object
            // still fails strict validation, including duplicate fields.
            if (start.IndexOf('{') < 0 && start.IndexOf('}') < 0 && !start.StartsWith("[",StringComparison.Ordinal))
                throw new IncompleteReply("模型没有给出动作 JSON");
            return answer;
        }
    }
}
