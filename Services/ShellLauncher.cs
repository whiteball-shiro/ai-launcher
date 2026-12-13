using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AILauncher.Models;

namespace AILauncher.Services
{
    public class StartMenuAppCandidate
    {
        public string Name { get; set; }
        public string Target { get; set; }
        public LaunchType LaunchType { get; set; }
        public string SourceTag { get; set; }
        public ImageSource Icon { get; set; }

        public string DisplayTarget
        {
            get { return string.Format("[{0}] {1}", SourceTag, Target); }
        }
    }

    public static class ShellLauncher
    {
        public static bool Launch(AppEntry entry, out string errorMessage)
        {
            errorMessage = null;
            if (!EntryRules.IsValidTarget(entry, out errorMessage))
            {
                return false;
            }

            string target = entry.Target == null ? string.Empty : entry.Target.Trim();
            if (string.IsNullOrEmpty(target))
            {
                errorMessage = "启动目标为空，请重新绑定入口。";
                return false;
            }

            try
            {
                switch (entry.LaunchType)
                {
                    case LaunchType.AppUserModelId:
                        return ActivateAppUserModelId(target, out errorMessage);

                    case LaunchType.Executable:
                    case LaunchType.Shortcut:
                        if (!File.Exists(target))
                        {
                            errorMessage = string.Format("找不到目标文件：{0}。可能已移动或卸载，请重新绑定入口。", target);
                            return false;
                        }
                        ProcessStartInfo filePsi = new ProcessStartInfo();
                        filePsi.FileName = target;
                        if (entry.LaunchType == LaunchType.Executable)
                            filePsi.WorkingDirectory = Path.GetDirectoryName(target);
                        filePsi.UseShellExecute = true;
                        using (Process launched = Process.Start(filePsi)) { }
                        return true;

                    case LaunchType.Url:
                        Uri uri;
                        if (!Uri.TryCreate(target, UriKind.Absolute, out uri) ||
                            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                        {
                            errorMessage = string.Format("网页地址无效：{0}。请填写以 http:// 或 https:// 开头的有效 URL。", target);
                            return false;
                        }
                        ProcessStartInfo urlPsi = new ProcessStartInfo();
                        urlPsi.FileName = uri.AbsoluteUri;
                        urlPsi.UseShellExecute = true;
                        using (Process launched = Process.Start(urlPsi)) { }
                        return true;

                    default:
                        errorMessage = "不支持的入口类型，请重新绑定入口。";
                        return false;
                }
            }
            catch (Exception ex)
            {
                errorMessage = string.Format("启动失败：{0}", ex.Message);
                return false;
            }
        }

        private static bool ActivateAppUserModelId(string appUserModelId, out string errorMessage)
        {
            errorMessage = null;

            // Verify the AUMID is actually registered in shell:AppsFolder first
            IShellItemImageFactory itemCheck = null;
            try
            {
                Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                int checkHr = SHCreateItemFromParsingName("shell:AppsFolder\\" + appUserModelId, IntPtr.Zero, ref iid, out itemCheck);
                if (checkHr != 0 || itemCheck == null)
                {
                    errorMessage = string.Format(
                        "在 shell:AppsFolder 中找不到 \"{0}\" (0x{1:X8})。应用可能未注册、已变更入口或已卸载，请在应用菜单中编辑入口。",
                        appUserModelId, checkHr);
                    return false;
                }
            }
            finally
            {
                if (itemCheck != null && Marshal.IsComObject(itemCheck))
                {
                    Marshal.ReleaseComObject(itemCheck);
                }
            }

            // Primary: IApplicationActivationManager (works directly for MSIX/UWP apps)
            IApplicationActivationManager manager = null;
            try
            {
                Type managerType = Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"));
                manager = (IApplicationActivationManager)Activator.CreateInstance(managerType);
                uint processId;
                int hr = manager.ActivateApplication(appUserModelId, null, ActivateOptions.None, out processId);
                if (hr == 0)
                {
                    return true;
                }

                // Win32 / Electron entries in shell:AppsFolder return E_INVALIDARG (0x80070057) from ActivateApplication;
                // launch them via ShellExecute on shell:AppsFolder\<AUMID>.
                if (hr == unchecked((int)0x80070057))
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    psi.Arguments = string.Format("\"shell:AppsFolder\\{0}\"", appUserModelId);
                    psi.UseShellExecute = true;
                    using (Process launched = Process.Start(psi)) { }
                    return true;
                }

                errorMessage = string.Format(
                    "无法在 shell:AppsFolder 中启动 \"{0}\" (错误码 0x{1:X8})。请在应用菜单中编辑入口。",
                    appUserModelId, hr);
                return false;
            }
            catch (COMException comEx)
            {
                errorMessage = string.Format(
                    "系统激活应用 \"{0}\" 失败 (0x{1:X8})：{2}",
                    appUserModelId, comEx.ErrorCode, comEx.Message);
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = string.Format("激活应用 \"{0}\" 失败：{1}", appUserModelId, ex.Message);
                return false;
            }
            finally
            {
                if (manager != null && Marshal.IsComObject(manager))
                {
                    Marshal.ReleaseComObject(manager);
                }
            }
        }

        public static ImageSource LoadEntryIcon(AppEntry entry, int size)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Target))
            {
                return null;
            }

            try
            {
                if (entry.LaunchType == LaunchType.AppUserModelId)
                {
                    string appId = entry.Target.Trim();
                    string executable = GetRegisteredDesktopExecutable(appId);
                    return ExtractShellItemIcon(executable, size) ??
                        ExtractShellItemIcon("shell:AppsFolder\\" + appId, size);
                }
                if (entry.LaunchType == LaunchType.Executable || entry.LaunchType == LaunchType.Shortcut)
                {
                    if (EntryRules.IsNetworkPath(entry.Target) || !File.Exists(entry.Target.Trim()))
                    {
                        return null;
                    }
                    return ExtractShellItemIcon(entry.Target.Trim(), size);
                }
            }
            catch
            {
                return null;
            }

            return null;
        }

        internal static string GetRegisteredDesktopExecutable(string appId, bool tracking = false)
        {
            object shell = null;
            object folder = null;
            object item = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null)
                    return null;

                shell = Activator.CreateInstance(shellType);
                folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
                if (folder == null)
                    return null;

                item = ((dynamic)folder).ParseName(appId);
                if (item == null)
                    return null;

                string path = ((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath") as string;
                // Browser profiles, PWAs and document links may all resolve to the same
                // executable. It is fine for their icon but not for choosing a window.
                if (tracking && !string.IsNullOrWhiteSpace(((dynamic)item).ExtendedProperty("System.Link.Arguments") as string))
                    return null;
                if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(path))
                    return null;

                return path;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
                if (folder != null) Marshal.ReleaseComObject(folder);
                if (shell != null) Marshal.ReleaseComObject(shell);
            }
        }

        public static ImageSource ExtractShellItemIcon(string parsingName, int size)
        {
            if (string.IsNullOrWhiteSpace(parsingName))
            {
                return null;
            }

            IShellItemImageFactory factory = null;
            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out factory);
                if (hr != 0 || factory == null)
                {
                    return null;
                }

                SIZE sz = new SIZE(size, size);
                hr = factory.GetImage(sz, SIIGBF.SIIGBF_ICONONLY | SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
                if (hr != 0 || hBitmap == IntPtr.Zero)
                {
                    return null;
                }

                BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (hBitmap != IntPtr.Zero)
                {
                    DeleteObject(hBitmap);
                }
                if (factory != null && Marshal.IsComObject(factory))
                {
                    Marshal.ReleaseComObject(factory);
                }
            }
        }

        public static List<StartMenuAppCandidate> GetStartMenuAndRegisteredApps()
        {
            List<StartMenuAppCandidate> results = new List<StartMenuAppCandidate>();
            HashSet<string> seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType != null)
                {
                    object shell = Activator.CreateInstance(shellType), folder = null, items = null;
                    try
                    {
                        folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
                        if (folder != null)
                        {
                            items = ((dynamic)folder).Items();
                            foreach (object item in (dynamic)items)
                            {
                                try
                                {
                                    string name = ((dynamic)item).Name as string;
                                    string path = ((dynamic)item).Path as string;
                                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path))
                                    {
                                        continue;
                                    }

                                    bool isExePath = path.IndexOf('\\') >= 0 &&
                                        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

                                    if (!seenTargets.Add(path))
                                    {
                                        continue;
                                    }

                                    StartMenuAppCandidate candidate = new StartMenuAppCandidate();
                                    candidate.Name = name.Trim();
                                    candidate.Target = path.Trim();
                                    candidate.LaunchType = isExePath ? LaunchType.Executable : LaunchType.AppUserModelId;
                                    candidate.SourceTag = isExePath ? "已安装应用 (.exe)" : "Windows 注册应用";
                                    results.Add(candidate);
                                }
                                catch (COMException) { /* Broken shell item; continue enumerating. */ }
                                catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
                                finally
                                {
                                    if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (items != null && Marshal.IsComObject(items)) Marshal.ReleaseComObject(items);
                        if (folder != null && Marshal.IsComObject(folder)) Marshal.ReleaseComObject(folder);
                        if (shell != null && Marshal.IsComObject(shell))
                        {
                            Marshal.ReleaseComObject(shell);
                        }
                    }
                }
            }
            catch
            {
            }

            AddStartMenuShortcuts(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                results,
                seenTargets);
            AddStartMenuShortcuts(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                results,
                seenTargets);

            // Always allow non-AI applications. The editor provides a separate AI-only filter.
            results.RemoveAll(c => c.Name.IndexOf("卸载", StringComparison.Ordinal) >= 0 ||
                c.Name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0);
            results.Sort(delegate(StartMenuAppCandidate a, StartMenuAppCandidate b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });

            return results;
        }

        private static void AddStartMenuShortcuts(
            string rootDir,
            List<StartMenuAppCandidate> results,
            HashSet<string> seenTargets)
        {
            if (string.IsNullOrWhiteSpace(rootDir) || !Directory.Exists(rootDir))
            {
                return;
            }

            try
            {
                string[] files = Directory.GetFiles(rootDir, "*.lnk", SearchOption.AllDirectories);
                foreach (string file in files)
                {
                    if (!seenTargets.Add(file))
                    {
                        continue;
                    }
                    StartMenuAppCandidate candidate = new StartMenuAppCandidate();
                    candidate.Name = Path.GetFileNameWithoutExtension(file);
                    candidate.Target = file;
                    candidate.LaunchType = LaunchType.Shortcut;
                    candidate.SourceTag = "开始菜单快捷方式 (.lnk)";
                    results.Add(candidate);
                }
            }
            catch
            {
            }
        }

        private enum ActivateOptions
        {
            None = 0x00000000
        }

        [ComImport]
        [Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager
        {
            [PreserveSig]
            int ActivateApplication(
                [In, MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                [In, MarshalAs(UnmanagedType.LPWStr)] string arguments,
                [In] ActivateOptions options,
                [Out] out uint processId);
        }

        [Flags]
        private enum SIIGBF
        {
            SIIGBF_RESIZETOFIT = 0x00,
            SIIGBF_BIGGERSIZEOK = 0x01,
            SIIGBF_MEMORYONLY = 0x02,
            SIIGBF_ICONONLY = 0x04,
            SIIGBF_THUMBNAILONLY = 0x08,
            SIIGBF_INCACHEONLY = 0x10
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;

            public SIZE(int cx, int cy)
            {
                this.cx = cx;
                this.cy = cy;
            }
        }

        [ComImport]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(
                [In] SIZE size,
                [In] SIIGBF flags,
                [Out] out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}
