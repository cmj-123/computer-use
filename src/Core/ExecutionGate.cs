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
        bool paused;

        public bool IsPaused { get { lock (sync) return paused; } }

        public void Reset()
        {
            lock (sync) paused = false;
        }

        public bool TogglePause()
        {
            lock (sync)
            {
                paused = !paused;
                return paused;
            }
        }

        public bool Takeover()
        {
            lock (sync)
            {
                if (paused) return false;
                paused = true;
                return true;
            }
        }

        public async Task WaitAsync(CancellationToken token)
        {
            while (IsPaused) await Task.Delay(80, token);
        }

        public void WaitBlocking(CancellationToken token)
        {
            while (IsPaused)
            {
                token.ThrowIfCancellationRequested();
                Thread.Sleep(40);
            }
        }
    }
}
