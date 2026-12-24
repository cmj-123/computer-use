using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace ComputerUse
{
    internal sealed partial class Agent
    {
        string zoomImage, zoomText;
        Rectangle zoomArea;
        string zoomTitle;
        DateTime zoomAtUtc;

        void ClearZoom()
        {
            zoomImage = null;
            zoomText = null;
            zoomArea = Rectangle.Empty;
            zoomTitle = null;
            zoomAtUtc = DateTime.MinValue;
        }

        // A close-up is captured from this machine's full-size frame when the
        // model asks for one. It travels with the next request only, and only
        // while the same area is still on screen.
        async Task<bool> CaptureZoom(Plan plan, ScreenFrame current, int version, CancellationToken token)
        {
            ClearZoom();
            var view = View;
            try
            {
                ScreenObservation shot = await Task.Run(delegate { return view.Capture(); }, token);
                using (shot)
                {
                    Check(version, token);
                    if (shot == null || shot.Bitmap == null || shot.Area != current.Area) return false;
                    string image = ZoomDetail.CropDataUrl(shot.Bitmap, plan);
                    Check(version, token);
                    zoomImage = image;
                    zoomArea = current.Area;
                    zoomTitle = current.ForegroundTitle;
                    zoomAtUtc = DateTime.UtcNow;
                    zoomText = "本轮附加的第一张图片是上一轮请求的局部放大特写（整图区域 x=" + plan.ZoomX +
                        " y=" + plan.ZoomY + " w=" + plan.ZoomW + " h=" + plan.ZoomH +
                        "，千分比），来自同一画面的高分辨率裁切，用于辨认小字、图标和数字；它不是最新整屏，最后一张图片才是最新整屏，位置判断和后续动作仍以最新整屏为准。";
                    previous = "已准备局部放大（区域 x=" + plan.ZoomX + " y=" + plan.ZoomY + " w=" + plan.ZoomW +
                        " h=" + plan.ZoomH + "）。下一轮附上清晰特写，先核对本区域再继续，不要重复请求同一区域。";
                    return true;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (FrameUnavailable) { return false; }
            catch (UserError) { return false; }
            catch (System.Runtime.InteropServices.COMException) { return false; }
            catch (System.IO.IOException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}
