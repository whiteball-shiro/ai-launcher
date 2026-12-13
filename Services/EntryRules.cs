using System;
using System.Globalization;
using System.IO;
using System.Linq;
using AILauncher.Models;

namespace AILauncher.Services
{
    internal static class EntryRules
    {
        private static readonly string[] AiClientKeywords =
        {
            "gpt", "openai", "codex", "claude", "anthropic", "gemini", "antigravity",
            "deepseek", "kimi", "moonshot", "copilot", "cursor", "windsurf", "codeium",
            "kiro", "opencode", "trae", "qoder", "zcode", "codeg", "cline",
            "roo code", "roocode", "aider", "augment code", "warp terminal",
            "grok", "xai", "perplexity", "poe", "cherry studio", "cherrystudio",
            "lm studio", "lmstudio", "ollama", "jan ai", "chatbox", "lobe chat",
            "lobechat", "anythingllm", "open webui", "qwen", "通义", "智谱", "zhipu",
            "codebuddy", "doubao", "豆包", "元宝", "yuanbao", "文心一言",
            "minimax", "mistral", "le chat", "openclaw", "magpie", "harness"
        };

        internal static bool IsAiClient(string displayName, string path, LaunchType type)
        {
            string name = displayName ?? string.Empty;
            string target = path ?? string.Empty;
            if (name.IndexOf("卸载", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            // Match the registered ID or the filename, never a containing folder.
            if (type == LaunchType.Executable || type == LaunchType.Shortcut)
            {
                int separator = Math.Max(target.LastIndexOf('/'), target.LastIndexOf((char)92));
                if (separator >= 0) target = target.Substring(separator + 1);
            }

            foreach (string keyword in AiClientKeywords)
            {
                // Short names can appear inside unrelated words, for example "power".
                if (keyword == "poe" || keyword == "xai" || keyword == "kiro" || keyword == "cline")
                {
                    string pattern = @"(?<![a-z0-9])" + keyword + @"(?![a-z0-9])";
                    if (System.Text.RegularExpressions.Regex.IsMatch(name, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
                        System.Text.RegularExpressions.Regex.IsMatch(target, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        return true;
                }
                else if (name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                         target.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        public static string Glyph(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "AI";
            var glyph = new StringInfo(name.Trim());
            return glyph.SubstringByTextElements(0, Math.Min(2, glyph.LengthInTextElements)).ToUpperInvariant();
        }

        public static bool IsNetworkPath(string value)
        {
            string path = (value ?? "").TrimStart();
            return path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
        }

        public static bool IsValidTarget(AppEntry entry, out string error)
        {
            string value = entry == null ? "" : (entry.Target ?? "").Trim();
            error = "应用入口无效，请编辑后重试。";
            if (value.Length == 0 || value.Any(char.IsControl)) return false;
            try
            {
                switch (entry.LaunchType)
                {
                    case LaunchType.Executable:
                    case LaunchType.Shortcut:
                        string ext = entry.LaunchType == LaunchType.Executable ? ".exe" : ".lnk";
                        if (IsNetworkPath(value))
                        {
                            error = "请选择本机的应用或快捷方式，不支持网络共享路径。";
                            return false;
                        }
                        if (!Path.IsPathRooted(value) ||
                            !string.Equals(Path.GetExtension(value), ext, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(Path.GetFullPath(value), value, StringComparison.OrdinalIgnoreCase))
                            return false;
                        if (!File.Exists(value))
                        {
                            error = "找不到入口文件，可能已移动或卸载。请在菜单中编辑入口。";
                            return false;
                        }
                        break;
                    case LaunchType.AppUserModelId:
                        if (value.Length > 512 || value.IndexOfAny(new[] { '"', '/', (char)92, ':' }) >= 0)
                            return false;
                        break;
                    case LaunchType.Url:
                        Uri uri;
                        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return false;
                        break;
                    default: return false;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException ||
                ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                return false;
            }
            error = null;
            return true;
        }

        // Two explicitly named models can share one local host (e.g. two profiles in
        // a desktop model runner). A duplicate icon or a duplicate model is still rejected.
        public static bool IsDuplicate(AppEntry a, AppEntry b)
        {
            if (!SameTarget(a, b)) return false;
            if (!a.HasLocalModel || !b.HasLocalModel ||
                string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)) return true;
            Uri first, second;
            if (!LocalModelClient.TryEndpoint(a.LocalEndpoint, out first) ||
                !LocalModelClient.TryEndpoint(b.LocalEndpoint, out second)) return true;
            return first.Equals(second) && string.Equals(a.LocalModel.Trim(), b.LocalModel.Trim(), StringComparison.Ordinal);
        }

        public static bool SameTarget(AppEntry a, AppEntry b)
        {
            if (a == null || b == null || a.LaunchType != b.LaunchType) return false;
            return string.Equals((a.Target ?? "").Trim(), (b.Target ?? "").Trim(),
                a.LaunchType == LaunchType.Url ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        }
    }
}
