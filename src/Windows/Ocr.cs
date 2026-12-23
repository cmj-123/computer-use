using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal static class Ocr
    {
        public static Task<string> ReadAsync(Bitmap bitmap, string locale, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult("");
        }
    }
}
