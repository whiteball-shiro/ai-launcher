using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AILauncher.Models;

namespace AILauncher.Services
{
    // Never identify a window solely by title, foreground state or process name.
    internal sealed class WindowTarget : ILaunchTarget
    {
        private AppEntry _entry;
        public string Identity { get { return PathName ?? AppId ?? _entry.Target; } }
        public IList<IManagedWindow> Find() { return NativeWindow.Find(this); }
        public bool Launch(out string error) { return ShellLauncher.Launch(_entry, out error); }
        public string PathName { get; private set; }
        public string AppId { get; private set; }
        public bool Trackable { get { return PathName != null || AppId != null; } }

        public static WindowTarget Resolve(AppEntry entry)
        {
            var target = new WindowTarget { _entry = entry };
            switch (entry.LaunchType)
            {
                case LaunchType.Executable:
                    target.PathName = Path.GetFullPath(entry.Target.Trim());
                    break;
                case LaunchType.AppUserModelId:
                    target.AppId = entry.Target.Trim();
                    target.PathName = ShellLauncher.GetRegisteredDesktopExecutable(target.AppId, tracking: true);
                    break;
                case LaunchType.Shortcut:
                    target.PathName = ShortcutExecutable(entry.Target.Trim());
                    break;
            }
            // Windows 11's inbox Notepad launcher can hand off to the packaged app.
            if (string.Equals(target.PathName, Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                StringComparison.OrdinalIgnoreCase)) target.AppId = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";
            return target;
        }

        private static string ShortcutExecutable(string path)
        {
            object shell = null, link = null;
            try
            {
                var type = Type.GetTypeFromProgID("WScript.Shell");
                if (type == null) return null;
                shell = Activator.CreateInstance(type);
                link = ((dynamic)shell).CreateShortcut(path);
                string target = ((dynamic)link).TargetPath as string;
                string args = ((dynamic)link).Arguments as string;
                // A shortcut to a document, browser profile or shell verb is not an app identity.
                if (string.IsNullOrWhiteSpace(target) || EntryRules.IsNetworkPath(target) || !string.IsNullOrWhiteSpace(args) ||
                    !string.Equals(Path.GetExtension(target), ".exe", StringComparison.OrdinalIgnoreCase)) return null;
                return Path.GetFullPath(target);
            }
            catch (Exception) { return null; }
            finally
            {
                if (link != null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link);
                if (shell != null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
            }
        }

        public bool Matches(string path, string appId)
        {
            if (!string.IsNullOrEmpty(AppId) && !string.IsNullOrEmpty(appId))
                return string.Equals(AppId, appId, StringComparison.OrdinalIgnoreCase);
            // Shared shell hosts do not identify a packaged application or a specific document.
            if (string.IsNullOrEmpty(PathName) || string.IsNullOrEmpty(path)) return false;
            string file = Path.GetFileName(path);
            if (string.Equals(file, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(file, "explorer.exe", StringComparison.OrdinalIgnoreCase)) return false;
            return string.Equals(PathName, path, StringComparison.OrdinalIgnoreCase);
        }
    }
}
