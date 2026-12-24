using System;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    // Shared pause gate used by the agent and tests. It makes user takeover a
    // state transition instead of a best-effort UI hint.
    internal sealed class ExecutionGate
    {
        readonly object sync = new object();
        TaskCompletionSource<bool> resumed;

        public bool IsPaused { get { lock (sync) return resumed != null; } }

        public void Reset()
        {
            TaskCompletionSource<bool> signal;
            lock (sync) { signal = resumed; resumed = null; }
            if (signal != null) signal.TrySetResult(true);
        }

        public bool TogglePause()
        {
            TaskCompletionSource<bool> signal;
            lock (sync)
            {
                signal = resumed;
                resumed = signal == null ? new TaskCompletionSource<bool>() : null;
            }
            if (signal != null) signal.TrySetResult(true);
            return signal == null;
        }

        public bool Takeover()
        {
            lock (sync)
            {
                if (resumed != null) return false;
                resumed = new TaskCompletionSource<bool>();
                return true;
            }
        }

        public async Task WaitAsync(CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                TaskCompletionSource<bool> signal;
                lock (sync) signal = resumed;
                if (signal == null) return;
                var cancelled = new TaskCompletionSource<bool>();
                using (token.Register(() => cancelled.TrySetResult(true)))
                    await Task.WhenAny(signal.Task, cancelled.Task).ConfigureAwait(false);
            }
        }

        public void WaitBlocking(CancellationToken token)
        {
            WaitAsync(token).GetAwaiter().GetResult();
        }
    }
}
