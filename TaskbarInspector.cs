using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TaskbarVolumeScroll
{
    public enum SurfaceKind
    {
        None = 0,
        OsdPopup = 1,
        WindowsTaskbar = 2,
        ThumbnailPreview = 3,
        ThirdPartyDock = 4
    }

    public class TaskbarTarget
    {
        public bool IsAppButton { get; set; }
        public string FriendlyName { get; set; }
        public string IconExePath { get; set; }
        public string RawAppId { get; set; }
        public Rectangle ButtonRect { get; set; }
        public Rectangle AnchorRect { get; set; }
        public SurfaceKind Surface { get; set; }
        public HashSet<uint> ProcessIds { get; set; }
        public HashSet<string> ExecutablePaths { get; set; }
        public HashSet<string> ProcessNames { get; set; }

        public TaskbarTarget()
        {
            FriendlyName = string.Empty;
            IconExePath = string.Empty;
            RawAppId = string.Empty;
            ButtonRect = Rectangle.Empty;
            AnchorRect = Rectangle.Empty;
            Surface = SurfaceKind.None;
            ProcessIds = new HashSet<uint>();
            ExecutablePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public string GetIdentityKey()
        {
            if (!IsAppButton) return string.Empty;
            if (!string.IsNullOrEmpty(RawAppId)) return "id:" + RawAppId.ToLowerInvariant();
            if (!string.IsNullOrEmpty(FriendlyName)) return "nm:" + FriendlyName.ToLowerInvariant();
            return "rc:" + ButtonRect.X + "," + ButtonRect.Y;
        }
    }

    public class TaskbarButtonInfo
    {
        public string RawAppId;
        public string RawName;
        public string CleanName;
        public Rectangle Rect;
    }

    public static class TaskbarInspector
    {
        private const uint GA_ROOT = 2;

        private static readonly string[] NonAppAutomationIds = new string[]
        {
            "StartButton",
            "SearchButton",
            "TaskViewButton",
            "WidgetsButton",
            "ChatButton",
            "CopilotButton",
            "SystemTrayIcon",
            "ClockButton",
            "ShowDesktop",
            "ShowDesktopButton",
            "NotificationCenterButton",
            "ControlCenterButton",
            "InputIndicatorButton",
            "LanguageButton",
            "VirtualTouchpadButton",
            "PenWorkspaceButton",
            "TouchKeyboardButton"
        };

        private static readonly string[] DockProcessKeywords = new string[]
        {
            "glass",
            "dock",
            "nexus",
            "seelen",
            "yasb",
            "rocket",
            "cairo",
            "mydock",
            "winstep",
            "objectdock",
            "zebar",
            "komorebi"
        };

        private static readonly HashSet<string> StopTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "com", "org", "net", "app", "client", "desktop", "microsoft", "windows",
            "exe", "bin", "ltd", "inc", "win32", "win64", "x64", "x86", "beta", "music",
            "audio", "appuser", "programs", "local", "users", "program", "files", "version"
        };

        private static readonly Regex LeadingAppPrefixRegex = new Regex(
            @"^\s*(?:приложение|application)\s+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex TrailingStatusRegex = new Regex(
            @"(?:\s*[-—–]\s*\d+\s+запущен.*|\s*[-—–]\s*запущено\s+окон.*|\s*[-—–]\s*\d+\s+(?:running|open)?\s*windows?.*|\s+закреплено|\s*,\s*закреплено|\s*,\s*pinned|\s+pinned)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex KnownFolderGuidRegex = new Regex(
            @"^\{([0-9A-Fa-f\-]{36})\}(.*)$",
            RegexOptions.Compiled);

        private static readonly Regex TokenSplitRegex = new Regex(
            @"[._!\\/\-\s:]+",
            RegexOptions.Compiled);

        private static readonly Guid IID_IPropertyStore = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
        private static readonly PROPERTYKEY PKEY_AppUserModel_ID = new PROPERTYKEY(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

        public static bool EnableThirdPartyDocks = true;

        public static SurfaceKind ClassifyPoint(int x, int y, IntPtr osdHwnd, out IntPtr rootHwnd)
        {
            rootHwnd = IntPtr.Zero;
            try
            {
                POINT pt;
                pt.X = x;
                pt.Y = y;
                IntPtr hwnd = WindowFromPoint(pt);
                if (hwnd == IntPtr.Zero)
                {
                    return SurfaceKind.None;
                }

                IntPtr root = GetAncestor(hwnd, GA_ROOT);
                if (root == IntPtr.Zero)
                {
                    root = hwnd;
                }
                rootHwnd = root;

                if (osdHwnd != IntPtr.Zero && root == osdHwnd)
                {
                    return SurfaceKind.OsdPopup;
                }

                StringBuilder sb = new StringBuilder(128);
                string cls = string.Empty;
                if (GetClassName(root, sb, sb.Capacity) > 0)
                {
                    cls = sb.ToString();
                }

                if (cls == "TaskListThumbnailWnd")
                {
                    return SurfaceKind.ThumbnailPreview;
                }
                if (cls == "Xaml_WindowedPopupClass")
                {
                    RECT pr;
                    if (GetWindowRect(root, out pr))
                    {
                        int pw = pr.Right - pr.Left;
                        int ph = pr.Bottom - pr.Top;
                        if (pw >= 100 && ph >= 80 && pw <= 1500 && ph <= 450 &&
                            x >= pr.Left && x <= pr.Right && y >= pr.Top && y <= pr.Bottom)
                        {
                            return SurfaceKind.ThumbnailPreview;
                        }
                    }
                    return SurfaceKind.None;
                }
                if (cls == "XamlExplorerHostIslandWindow")
                {
                    Rectangle thumb = GetAnyVisibleThumbnailRect();
                    if (!thumb.IsEmpty && thumb.Contains(x, y))
                    {
                        return SurfaceKind.ThumbnailPreview;
                    }
                    return SurfaceKind.None;
                }
                if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                {
                    return SurfaceKind.WindowsTaskbar;
                }

                // Check if (x, y) is inside a visible Windows taskbar rectangle (handles overlays sitting above taskbar)
                if (IsPointInWindowClassRect(x, y, "Shell_TrayWnd") ||
                    IsPointInWindowClassRect(x, y, "Shell_SecondaryTrayWnd"))
                {
                    return SurfaceKind.WindowsTaskbar;
                }

                // Check if root window belongs to a third-party dock (e.g., Glass Dock)
                if (EnableThirdPartyDocks && IsThirdPartyDockWindow(root, cls, x, y))
                {
                    return SurfaceKind.ThirdPartyDock;
                }
            }
            catch
            {
            }

            return SurfaceKind.None;
        }

        private static bool IsPointInWindowClassRect(int x, int y, string className)
        {
            IntPtr h = FindWindow(className, null);
            if (h == IntPtr.Zero || !IsWindowVisible(h))
            {
                return false;
            }
            RECT r;
            if (GetWindowRect(h, out r))
            {
                return x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom;
            }
            return false;
        }

        private static bool IsThirdPartyDockWindow(IntPtr root, string cls, int x, int y)
        {
            // Ignore obvious normal windows / desktop
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "CabinetWClass")
            {
                return false;
            }

            RECT r;
            if (!GetWindowRect(root, out r))
            {
                return false;
            }

            int width = r.Right - r.Left;
            int height = r.Bottom - r.Top;
            if (width < 120 || height < 24 || height > 360)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(cls) && cls.StartsWith("GlassDock", StringComparison.OrdinalIgnoreCase))
            {
                // Only match the actual bottom dock bar region so scrolling above Glass Dock passes through to apps
                return y >= r.Bottom - 115;
            }

            // Must be near top or bottom screen edge to qualify as a dock/bar
            Rectangle bounds = Screen.FromPoint(new Point(r.Left + width / 2, r.Top + height / 2)).Bounds;
            bool nearBottom = Math.Abs(r.Bottom - bounds.Bottom) <= 30;
            bool nearTop = Math.Abs(r.Top - bounds.Top) <= 30;
            if (!nearBottom && !nearTop)
            {
                return false;
            }

            uint pid;
            GetWindowThreadProcessId(root, out pid);
            if (pid != 0)
            {
                string procName = ProcessUtils.GetProcessNameSafe(pid, ProcessUtils.GetExecutablePath(pid));
                if (!string.IsNullOrEmpty(procName))
                {
                    for (int i = 0; i < DockProcessKeywords.Length; i++)
                    {
                        if (procName.IndexOf(DockProcessKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                }
            }

            return true;
        }

        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        private static bool GetAccurateWindowRect(IntPtr hwnd, out Rectangle rect)
        {
            rect = Rectangle.Empty;
            RECT r;
            int hr = -1;
            try
            {
                hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT)));
                if (hr == 0)
                {
                    rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    if (rect.Width > 0 && rect.Height > 0)
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            if (GetWindowRect(hwnd, out r))
            {
                rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                return rect.Width > 0 && rect.Height > 0;
            }
            return false;
        }

        public static Rectangle GetAnyVisibleThumbnailRect()
        {
            Rectangle xamlThumb = GetWin11XamlThumbnailRect(int.MinValue);
            if (!xamlThumb.IsEmpty)
            {
                return xamlThumb;
            }

            IntPtr h = FindWindow("TaskListThumbnailWnd", null);
            if (h != IntPtr.Zero && IsWindowVisible(h))
            {
                Rectangle rect;
                if (GetAccurateWindowRect(h, out rect) && rect.Width > 20 && rect.Height > 20)
                {
                    return rect;
                }
            }
            return Rectangle.Empty;
        }

        public static Rectangle GetVisibleThumbnailRectNear(int x)
        {
            Rectangle xamlThumb = GetWin11XamlThumbnailRect(x);
            if (!xamlThumb.IsEmpty)
            {
                return xamlThumb;
            }

            Rectangle best = Rectangle.Empty;
            int bestDist = int.MaxValue;

            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hwnd))
                {
                    return true;
                }

                StringBuilder sb = new StringBuilder(128);
                if (GetClassName(hwnd, sb, sb.Capacity) <= 0)
                {
                    return true;
                }

                if (sb.ToString() != "TaskListThumbnailWnd")
                {
                    return true;
                }

                Rectangle rect;
                if (GetAccurateWindowRect(hwnd, out rect) && rect.Width > 20 && rect.Height > 20)
                {
                    int centerX = rect.Left + rect.Width / 2;
                    int dist = Math.Abs(centerX - x);
                    if (dist <= 380 && dist < bestDist)
                    {
                        bestDist = dist;
                        best = rect;
                    }
                }
                return true;
            }, IntPtr.Zero);

            return best;
        }

        private static Rectangle GetWin11XamlThumbnailRect(int nearX)
        {
            Rectangle bestPopup = Rectangle.Empty;
            int bestPopupDist = int.MaxValue;
            Rectangle bestInputSite = Rectangle.Empty;
            int bestInputDist = int.MaxValue;

            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hwnd))
                {
                    return true;
                }

                StringBuilder sb = new StringBuilder(128);
                if (GetClassName(hwnd, sb, sb.Capacity) <= 0)
                {
                    return true;
                }

                string cls = sb.ToString();
                if (cls == "Xaml_WindowedPopupClass")
                {
                    uint pid;
                    GetWindowThreadProcessId(hwnd, out pid);
                    string procName = pid != 0 ? ProcessUtils.GetProcessNameSafe(pid, ProcessUtils.GetExecutablePath(pid)) : string.Empty;
                    if (!string.Equals(procName, "explorer", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    Rectangle rect;
                    if (GetAccurateWindowRect(hwnd, out rect) &&
                        rect.Width >= 100 && rect.Height >= 80 && rect.Width <= 1500 && rect.Height <= 450)
                    {
                        if (nearX == int.MinValue)
                        {
                            bestPopup = rect;
                            return false;
                        }
                        int dist = Math.Abs((rect.Left + rect.Width / 2) - nearX);
                        if (dist < bestPopupDist)
                        {
                            bestPopupDist = dist;
                            bestPopup = rect;
                        }
                    }
                    return true;
                }

                if (cls == "XamlExplorerHostIslandWindow")
                {
                    EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr childParam)
                    {
                        if (!IsWindowVisible(child))
                        {
                            return true;
                        }

                        StringBuilder csb = new StringBuilder(128);
                        if (GetClassName(child, csb, csb.Capacity) <= 0)
                        {
                            return true;
                        }

                        if (csb.ToString() != "Windows.UI.Input.InputSite.WindowClass")
                        {
                            return true;
                        }

                        RECT r;
                        if (GetWindowRect(child, out r))
                        {
                            Rectangle rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                            if (rect.Width >= 100 && rect.Height >= 80 && rect.Width <= 1500 && rect.Height <= 450)
                            {
                                if (nearX == int.MinValue)
                                {
                                    bestInputSite = rect;
                                    return false;
                                }

                                int centerX = rect.Left + rect.Width / 2;
                                int dist = Math.Abs(centerX - nearX);
                                if (dist < bestInputDist)
                                {
                                    bestInputDist = dist;
                                    bestInputSite = rect;
                                }
                            }
                        }
                        return true;
                    }, IntPtr.Zero);
                }

                return true;
            }, IntPtr.Zero);

            if (!bestPopup.IsEmpty)
            {
                return bestPopup;
            }
            return bestInputSite;
        }

        public static Rectangle GetWin11XamlThumbnailRectViaUia3(int nearX)
        {
            Rectangle fast = GetVisibleThumbnailRectNear(nearX);
            if (!fast.IsEmpty)
            {
                return fast;
            }

            Rectangle union = Rectangle.Empty;
            Uia3.IUIAutomation uia = null;
            Uia3.IUIAutomationCondition trueCond = null;

            try
            {
                uia = (Uia3.IUIAutomation)(new Uia3.CUIAutomation());
                uia.CreateTrueCondition(out trueCond);

                EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hwnd))
                    {
                        return true;
                    }

                    StringBuilder sb = new StringBuilder(128);
                    if (GetClassName(hwnd, sb, sb.Capacity) <= 0)
                    {
                        return true;
                    }

                    if (sb.ToString() != "XamlExplorerHostIslandWindow")
                    {
                        return true;
                    }

                    IntPtr bridge = FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
                    if (bridge == IntPtr.Zero)
                    {
                        bridge = hwnd;
                    }

                    Uia3.IUIAutomationElement root = null;
                    Uia3.IUIAutomationElementArray arr = null;
                    try
                    {
                        uia.ElementFromHandle(bridge, out root);
                        if (root == null) return true;
                        root.FindAll(Uia3.TreeScope_Descendants, trueCond, out arr);
                        if (arr == null) return true;

                        int len = arr.get_Length();
                        for (int i = 0; i < len; i++)
                        {
                            Uia3.IUIAutomationElement el = null;
                            try
                            {
                                arr.GetElement(i, out el);
                                if (el == null) continue;
                                Rectangle r = el.get_CurrentBoundingRectangle().ToRectangle();
                                if (r.Width >= 140 && r.Height >= 80 && r.Width <= 1500 && r.Height <= 450)
                                {
                                    if (union.IsEmpty)
                                    {
                                        union = r;
                                    }
                                    else
                                    {
                                        union = Rectangle.Union(union, r);
                                    }
                                }
                            }
                            catch
                            {
                            }
                            finally
                            {
                                Uia3.Release(el);
                            }
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        Uia3.Release(arr);
                        Uia3.Release(root);
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
            }
            finally
            {
                Uia3.Release(trueCond);
                Uia3.Release(uia);
            }

            return union;
        }

        public static List<TaskbarButtonInfo> EnumerateWin11TaskbarButtons()
        {
            List<TaskbarButtonInfo> result = new List<TaskbarButtonInfo>();
            Uia3.IUIAutomation uia = null;
            Uia3.IUIAutomationCondition trueCond = null;

            try
            {
                uia = (Uia3.IUIAutomation)(new Uia3.CUIAutomation());
                uia.CreateTrueCondition(out trueCond);

                EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
                {
                    StringBuilder sb = new StringBuilder(64);
                    if (GetClassName(hwnd, sb, sb.Capacity) <= 0)
                    {
                        return true;
                    }
                    string cls = sb.ToString();
                    if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd")
                    {
                        return true;
                    }

                    IntPtr bridge = FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
                    if (bridge == IntPtr.Zero)
                    {
                        return true;
                    }

                    Uia3.IUIAutomationElement root = null;
                    Uia3.IUIAutomationElementArray arr = null;
                    try
                    {
                        uia.ElementFromHandle(bridge, out root);
                        if (root == null) return true;
                        root.FindAll(Uia3.TreeScope_Descendants, trueCond, out arr);
                        if (arr == null) return true;

                        int len = arr.get_Length();
                        for (int i = 0; i < len; i++)
                        {
                            Uia3.IUIAutomationElement el = null;
                            try
                            {
                                arr.GetElement(i, out el);
                                if (el == null) continue;

                                string autoId = el.get_CurrentAutomationId() ?? string.Empty;
                                string elCls = el.get_CurrentClassName() ?? string.Empty;

                                if (IsNonAppControl(autoId, elCls)) continue;

                                bool isAppBtn = autoId.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase) ||
                                                elCls.IndexOf("TaskListButton", StringComparison.OrdinalIgnoreCase) >= 0;
                                if (!isAppBtn) continue;

                                string rawName = el.get_CurrentName() ?? string.Empty;
                                string rawAppId = autoId.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase)
                                    ? autoId.Substring(6).Trim()
                                    : string.Empty;

                                Uia3.tagRECT tr = el.get_CurrentBoundingRectangle();
                                TaskbarButtonInfo bi = new TaskbarButtonInfo();
                                bi.RawAppId = ExpandKnownFolderPath(rawAppId);
                                bi.RawName = rawName;
                                bi.CleanName = CleanDisplayName(rawName);
                                bi.Rect = tr.ToRectangle();
                                result.Add(bi);
                            }
                            catch
                            {
                            }
                            finally
                            {
                                Uia3.Release(el);
                            }
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        Uia3.Release(arr);
                        Uia3.Release(root);
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch
            {
            }
            finally
            {
                Uia3.Release(trueCond);
                Uia3.Release(uia);
            }

            return result;
        }

        public static TaskbarTarget InspectPoint(int x, int y, IntPtr osdHwnd, List<AudioSessionInfo> sessions)
        {
            TaskbarTarget target = new TaskbarTarget();
            IntPtr rootHwnd;
            SurfaceKind kind = ClassifyPoint(x, y, osdHwnd, out rootHwnd);
            if (kind == SurfaceKind.None || kind == SurfaceKind.OsdPopup)
            {
                return target;
            }

            target.Surface = kind;
            string expandedAppId = string.Empty;
            string cleanName = string.Empty;
            Rectangle btnRect = Rectangle.Empty;
            bool foundButton = false;

            // 1. Windows 11 DesktopWindowContentBridge hit-test (works even under transparent overlays!)
            if (kind == SurfaceKind.WindowsTaskbar || kind == SurfaceKind.ThirdPartyDock)
            {
                List<TaskbarButtonInfo> buttons = EnumerateWin11TaskbarButtons();
                for (int i = 0; i < buttons.Count; i++)
                {
                    TaskbarButtonInfo b = buttons[i];
                    if (!b.Rect.IsEmpty && b.Rect.Contains(x, y))
                    {
                        expandedAppId = b.RawAppId;
                        cleanName = b.CleanName;
                        btnRect = b.Rect;
                        foundButton = true;
                        break;
                    }
                }
            }

            // 2. Fallback: COM UIA v3 ElementFromPoint + walk up (Win10 taskbar, thumbnails, third-party docks)
            if (!foundButton)
            {
                foundButton = TryInspectWithUia3FromPoint(x, y, kind, out expandedAppId, out cleanName, out btnRect);
            }

            if (!foundButton)
            {
                return target;
            }

            target.IsAppButton = true;
            target.RawAppId = expandedAppId;
            target.FriendlyName = !string.IsNullOrEmpty(cleanName) ? cleanName : GetFallbackNameFromAppId(expandedAppId);
            target.ButtonRect = btnRect;

            // Determine anchor rect: prefer visible thumbnail preview window if present near cursor/button
            int anchorX = btnRect.IsEmpty ? x : (btnRect.Left + btnRect.Width / 2);
            Rectangle thumbRect = GetVisibleThumbnailRectNear(anchorX);
            if (!thumbRect.IsEmpty)
            {
                target.AnchorRect = thumbRect;
            }
            else if (!btnRect.IsEmpty)
            {
                target.AnchorRect = btnRect;
            }
            else
            {
                RECT wr;
                if (rootHwnd != IntPtr.Zero && GetWindowRect(rootHwnd, out wr))
                {
                    target.AnchorRect = Rectangle.FromLTRB(x - 20, wr.Top, x + 20, wr.Bottom);
                }
                else
                {
                    target.AnchorRect = new Rectangle(x - 20, y - 20, 40, 40);
                }
            }

            List<WindowInfo> windows = EnumerateVisibleWindows();
            ResolveTargets(target, expandedAppId, cleanName, windows, sessions);

            if (string.IsNullOrEmpty(target.IconExePath))
            {
                if (!string.IsNullOrEmpty(expandedAppId) && File.Exists(expandedAppId))
                {
                    target.IconExePath = expandedAppId;
                }
                else
                {
                    foreach (string exe in target.ExecutablePaths)
                    {
                        if (File.Exists(exe))
                        {
                            target.IconExePath = exe;
                            break;
                        }
                    }
                }
            }

            return target;
        }

        private static bool TryInspectWithUia3FromPoint(
            int x,
            int y,
            SurfaceKind kind,
            out string expandedAppId,
            out string cleanName,
            out Rectangle btnRect)
        {
            expandedAppId = string.Empty;
            cleanName = string.Empty;
            btnRect = Rectangle.Empty;

            Uia3.IUIAutomation uia = null;
            Uia3.IUIAutomationTreeWalker walker = null;
            Uia3.IUIAutomationElement cur = null;

            try
            {
                uia = (Uia3.IUIAutomation)(new Uia3.CUIAutomation());
                uia.get_RawViewWalker(out walker);

                Uia3.tagPOINT pt;
                pt.x = x;
                pt.y = y;
                uia.ElementFromPoint(pt, out cur);

                for (int depth = 0; depth < 10 && cur != null; depth++)
                {
                    string autoId = cur.get_CurrentAutomationId() ?? string.Empty;
                    string cls = cur.get_CurrentClassName() ?? string.Empty;
                    string name = cur.get_CurrentName() ?? string.Empty;
                    string help = cur.get_CurrentHelpText() ?? string.Empty;
                    int ctrlType = cur.get_CurrentControlType();
                    Rectangle rect = cur.get_CurrentBoundingRectangle().ToRectangle();

                    if (IsNonAppControl(autoId, cls))
                    {
                        return false;
                    }

                    if (autoId.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase))
                    {
                        expandedAppId = ExpandKnownFolderPath(autoId.Substring(6).Trim());
                        cleanName = CleanDisplayName(name);
                        btnRect = rect;
                        return true;
                    }

                    if (cls.IndexOf("TaskListButton", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        cleanName = CleanDisplayName(name);
                        btnRect = rect;
                        return !string.IsNullOrEmpty(cleanName);
                    }

                    if (kind == SurfaceKind.ThumbnailPreview &&
                        (ctrlType == Uia3.UIA_ListItemControlTypeId || ctrlType == Uia3.UIA_ButtonControlTypeId) &&
                        !string.IsNullOrWhiteSpace(name))
                    {
                        cleanName = CleanDisplayName(name);
                        btnRect = rect;
                        return true;
                    }

                    if (kind == SurfaceKind.ThirdPartyDock)
                    {
                        string candidate = !string.IsNullOrWhiteSpace(name) ? name : help;
                        if (!string.IsNullOrWhiteSpace(candidate) &&
                            candidate.IndexOf("Glass Dock", StringComparison.OrdinalIgnoreCase) < 0 &&
                            (ctrlType == Uia3.UIA_ButtonControlTypeId ||
                             ctrlType == Uia3.UIA_ListItemControlTypeId ||
                             ctrlType == Uia3.UIA_MenuItemControlTypeId ||
                             ctrlType == Uia3.UIA_ImageControlTypeId ||
                             !rect.IsEmpty && rect.Width <= 240))
                        {
                            cleanName = CleanDisplayName(candidate);
                            btnRect = rect;
                            return !string.IsNullOrEmpty(cleanName);
                        }
                    }

                    Uia3.IUIAutomationElement parent = null;
                    walker.GetParentElement(cur, out parent);
                    Uia3.Release(cur);
                    cur = parent;
                }
            }
            catch
            {
            }
            finally
            {
                Uia3.Release(cur);
                Uia3.Release(walker);
                Uia3.Release(uia);
            }

            return false;
        }

        public static string CleanDisplayName(string rawName)
        {
            if (string.IsNullOrEmpty(rawName))
            {
                return string.Empty;
            }

            string s = rawName.Replace('\u00A0', ' ').Trim();
            s = LeadingAppPrefixRegex.Replace(s, string.Empty).Trim();

            // Strip trailing status phrases (may appear combined, e.g. "—1 запущенное окно закреплено")
            for (int i = 0; i < 3; i++)
            {
                string next = TrailingStatusRegex.Replace(s, string.Empty).Trim();
                if (next == s) break;
                s = next;
            }

            return s;
        }

        public static void ResolveTargetsForDiag(TaskbarTarget target, string appId, string cleanName, List<AudioSessionInfo> sessions)
        {
            List<WindowInfo> windows = EnumerateVisibleWindows();
            ResolveTargets(target, appId, cleanName, windows, sessions);
        }

        private static bool IsNonAppControl(string autoId, string className)
        {
            if (!string.IsNullOrEmpty(autoId))
            {
                for (int i = 0; i < NonAppAutomationIds.Length; i++)
                {
                    if (autoId.IndexOf(NonAppAutomationIds[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            if (!string.IsNullOrEmpty(className))
            {
                if (className.IndexOf("TrayClock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    className.IndexOf("TrayShowDesktop", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    className.IndexOf("TrayButton", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static string ExpandKnownFolderPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            Match m = KnownFolderGuidRegex.Match(path);
            if (!m.Success)
            {
                return path;
            }

            try
            {
                Guid folderId = new Guid(m.Groups[1].Value);
                IntPtr pPath;
                if (SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out pPath) == 0 && pPath != IntPtr.Zero)
                {
                    string folderPath = Marshal.PtrToStringUni(pPath);
                    Marshal.FreeCoTaskMem(pPath);
                    if (!string.IsNullOrEmpty(folderPath))
                    {
                        return folderPath + m.Groups[2].Value;
                    }
                }
            }
            catch
            {
            }

            return path;
        }

        private static string GetFallbackNameFromAppId(string appId)
        {
            if (string.IsNullOrEmpty(appId))
            {
                return "Приложение";
            }

            try
            {
                if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return Path.GetFileNameWithoutExtension(appId);
                }
            }
            catch
            {
            }

            return appId;
        }

        private static List<string> ExtractTokens(string input)
        {
            List<string> tokens = new List<string>();
            if (string.IsNullOrEmpty(input))
            {
                return tokens;
            }

            string normalized = input;
            if (normalized.IndexOf('\\') >= 0 && normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                normalized = GetFileNameNoExt(normalized);
            }

            string[] parts = TokenSplitRegex.Split(normalized);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length < 3) continue;
                if (StopTokens.Contains(p)) continue;
                if (!tokens.Contains(p))
                {
                    tokens.Add(p);
                }
            }
            return tokens;
        }

        private static void ResolveTargets(
            TaskbarTarget target,
            string appId,
            string cleanName,
            List<WindowInfo> windows,
            List<AudioSessionInfo> sessions)
        {
            // Strategy 1: Exact AppId match against session ExePath / Aumid or window Aumid
            if (!string.IsNullOrEmpty(appId))
            {
                for (int i = 0; i < sessions.Count; i++)
                {
                    AudioSessionInfo s = sessions[i];
                    if (EqualsIgnoreCase(s.ExecutablePath, appId) ||
                        EqualsIgnoreCase(s.Aumid, appId))
                    {
                        AddSessionMatch(target, s);
                    }
                }

                for (int i = 0; i < windows.Count; i++)
                {
                    WindowInfo w = windows[i];
                    if (EqualsIgnoreCase(w.ExePath, appId) ||
                        EqualsIgnoreCase(w.Aumid, appId))
                    {
                        AddWindowMatch(target, w);
                    }
                }
            }

            // Strategy 2: Token matching from AppId (e.g. "Valve.Steam.Client" -> "steam", "com.soundlex.app" -> "soundlex")
            if (target.ProcessIds.Count == 0 && !string.IsNullOrEmpty(appId))
            {
                List<string> appTokens = ExtractTokens(appId);
                for (int t = 0; t < appTokens.Count; t++)
                {
                    string tok = appTokens[t];
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        AudioSessionInfo s = sessions[i];
                        if (EqualsIgnoreCase(s.ProcessName, tok) ||
                            EqualsIgnoreCase(GetFileNameNoExt(s.ExecutablePath), tok) ||
                            ContainsIgnoreCase(s.ProcessName, tok) ||
                            ContainsIgnoreCase(s.FileDescription, tok) ||
                            ContainsIgnoreCase(s.ProductName, tok) ||
                            ContainsIgnoreCase(s.Aumid, tok))
                        {
                            AddSessionMatch(target, s);
                        }
                    }

                    for (int i = 0; i < windows.Count; i++)
                    {
                        WindowInfo w = windows[i];
                        if (EqualsIgnoreCase(w.ProcessName, tok) ||
                            ContainsIgnoreCase(w.ProcessName, tok))
                        {
                            AddWindowMatch(target, w);
                        }
                    }
                }
            }

            // Strategy 3: Match cleaned display name against visible top-level window titles
            if (target.ProcessIds.Count == 0 && !string.IsNullOrEmpty(cleanName))
            {
                for (int i = 0; i < windows.Count; i++)
                {
                    WindowInfo w = windows[i];
                    if (string.IsNullOrEmpty(w.Title)) continue;

                    if (EqualsIgnoreCase(w.Title, cleanName) ||
                        ContainsIgnoreCase(w.Title, cleanName) ||
                        ContainsIgnoreCase(cleanName, w.Title))
                    {
                        AddWindowMatch(target, w);
                    }
                }
            }

            // Strategy 4: Match cleaned display name (and its tokens) against session metadata
            if (target.ProcessIds.Count == 0 && !string.IsNullOrEmpty(cleanName))
            {
                for (int i = 0; i < sessions.Count; i++)
                {
                    AudioSessionInfo s = sessions[i];
                    if (EqualsIgnoreCase(s.FileDescription, cleanName) ||
                        EqualsIgnoreCase(s.ProductName, cleanName) ||
                        EqualsIgnoreCase(s.DisplayName, cleanName) ||
                        EqualsIgnoreCase(s.ProcessName, cleanName) ||
                        ContainsIgnoreCase(s.FileDescription, cleanName) ||
                        ContainsIgnoreCase(cleanName, s.FileDescription) ||
                        ContainsIgnoreCase(s.ProductName, cleanName) ||
                        ContainsIgnoreCase(cleanName, s.ProductName) ||
                        ContainsIgnoreCase(s.ProcessName, cleanName) ||
                        ContainsIgnoreCase(cleanName, s.ProcessName))
                    {
                        AddSessionMatch(target, s);
                    }
                }

                if (target.ProcessIds.Count == 0)
                {
                    List<string> nameTokens = ExtractTokens(cleanName);
                    for (int t = 0; t < nameTokens.Count; t++)
                    {
                        string tok = nameTokens[t];
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            AudioSessionInfo s = sessions[i];
                            if (EqualsIgnoreCase(s.ProcessName, tok) ||
                                ContainsIgnoreCase(s.ProcessName, tok) ||
                                ContainsIgnoreCase(s.FileDescription, tok) ||
                                ContainsIgnoreCase(s.ProductName, tok))
                            {
                                AddSessionMatch(target, s);
                            }
                        }
                    }
                }
            }

            // Helper expansion: e.g. steam -> steamwebhelper
            if (target.ProcessNames.Contains("steam"))
            {
                target.ProcessNames.Add("steamwebhelper");
            }
            else if (target.ProcessNames.Contains("steamwebhelper"))
            {
                target.ProcessNames.Add("steam");
            }
        }

        private static string GetFileNameNoExt(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            try
            {
                return Path.GetFileNameWithoutExtension(path);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool EqualsIgnoreCase(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return false;
            }
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle) || needle.Length < 3)
            {
                return false;
            }
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void AddSessionMatch(TaskbarTarget target, AudioSessionInfo s)
        {
            if (s.ProcessId != 0) target.ProcessIds.Add(s.ProcessId);
            if (!string.IsNullOrEmpty(s.ExecutablePath))
            {
                target.ExecutablePaths.Add(s.ExecutablePath);
                if (string.IsNullOrEmpty(target.IconExePath))
                {
                    target.IconExePath = s.ExecutablePath;
                }
            }
            if (!string.IsNullOrEmpty(s.ProcessName)) target.ProcessNames.Add(s.ProcessName);
        }

        private static void AddWindowMatch(TaskbarTarget target, WindowInfo w)
        {
            if (w.ProcessId != 0) target.ProcessIds.Add(w.ProcessId);
            if (!string.IsNullOrEmpty(w.ExePath))
            {
                target.ExecutablePaths.Add(w.ExePath);
                if (string.IsNullOrEmpty(target.IconExePath))
                {
                    target.IconExePath = w.ExePath;
                }
            }
            if (!string.IsNullOrEmpty(w.ProcessName)) target.ProcessNames.Add(w.ProcessName);
        }

        private class WindowInfo
        {
            public IntPtr Hwnd;
            public uint ProcessId;
            public string Title;
            public string ExePath;
            public string ProcessName;
            public string Aumid;
        }

        private static List<WindowInfo> EnumerateVisibleWindows()
        {
            List<WindowInfo> list = new List<WindowInfo>();
            EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hwnd))
                {
                    return true;
                }

                int len = GetWindowTextLength(hwnd);
                if (len <= 0)
                {
                    return true;
                }

                StringBuilder sb = new StringBuilder(len + 1);
                GetWindowText(hwnd, sb, sb.Capacity);
                string title = sb.ToString();
                if (string.IsNullOrWhiteSpace(title))
                {
                    return true;
                }

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0)
                {
                    return true;
                }

                string exePath = ProcessUtils.GetExecutablePath(pid);
                string procName = ProcessUtils.GetProcessNameSafe(pid, exePath);
                string aumid = GetWindowAumid(hwnd);

                WindowInfo wi = new WindowInfo();
                wi.Hwnd = hwnd;
                wi.ProcessId = pid;
                wi.Title = title;
                wi.ExePath = exePath;
                wi.ProcessName = procName;
                wi.Aumid = aumid;
                list.Add(wi);
                return true;
            }, IntPtr.Zero);

            return list;
        }

        private static string GetWindowAumid(IntPtr hwnd)
        {
            IPropertyStore store = null;
            try
            {
                Guid iid = IID_IPropertyStore;
                int hr = SHGetPropertyStoreForWindow(hwnd, ref iid, out store);
                if (hr != 0 || store == null)
                {
                    return string.Empty;
                }

                PROPERTYKEY key = PKEY_AppUserModel_ID;
                PROPVARIANT pv;
                hr = store.GetValue(ref key, out pv);
                if (hr == 0 && pv.vt == 31 && pv.ptrVal != IntPtr.Zero)
                {
                    string val = Marshal.PtrToStringUni(pv.ptrVal);
                    PropVariantClear(ref pv);
                    return val ?? string.Empty;
                }
                PropVariantClear(ref pv);
            }
            catch
            {
            }
            finally
            {
                if (store != null && Marshal.IsComObject(store))
                {
                    try
                    {
                        Marshal.FinalReleaseComObject(store);
                    }
                    catch
                    {
                    }
                }
            }

            return string.Empty;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;

            public PROPERTYKEY(Guid formatId, uint propertyId)
            {
                fmtid = formatId;
                pid = propertyId;
            }
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)]
            public ushort vt;
            [FieldOffset(8)]
            public IntPtr ptrVal;
        }

        [ComImport]
        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out uint cProps);
            [PreserveSig]
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig]
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
            [PreserveSig]
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
            [PreserveSig]
            int Commit();
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        [DllImport("shell32.dll")]
        private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IPropertyStore propertyStore);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);
    }
}
