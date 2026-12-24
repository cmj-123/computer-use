using System;

namespace ComputerUse
{
    // Chooses the speech recognizer. Auto prefers the DeepSeek endpoint's
    // cloud dictation when a DeepSeek key is configured; other providers and
    // keyless setups stay on the local Windows recognizer.
    internal static class AsrPolicy
    {
        internal static bool UseRemote(AppSettings settings)
        {
            if (settings == null) return false;
            string mode = (settings.AsrMode ?? "").Trim().ToLowerInvariant();
            if (mode != "auto" && mode != "local" && mode != "deepseek")
                mode = settings.DeepSeekAsrEnabled ? "deepseek" : "auto";
            if (mode == "local") return false;
            if (mode == "deepseek") return true;
            if (settings.DeepSeekAsrEnabled) return true;
            return ProviderCatalog.DetectPresetId(settings.BaseUrl, settings.Model) == "deepseek" &&
                !String.IsNullOrWhiteSpace(settings.ApiKey);
        }

        internal static string Label(AppSettings settings)
        {
            return UseRemote(settings) ? "DeepSeek 听写" : "Windows 本机识别";
        }
    }
}
