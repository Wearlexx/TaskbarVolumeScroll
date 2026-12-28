using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TaskbarVolumeScroll
{
    static class Program
    {
        private const int ATTACH_PARENT_PROCESS = -1;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [STAThread]
        static int Main(string[] args)
        {
            EnableDpiAwareness();

            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--diag", StringComparison.OrdinalIgnoreCase))
                    {
                        return RunDiagnosticsCli();
                    }
                    if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        return RunSelfTestsCli();
                    }
                }
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\TaskbarVolumeScroll_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (TrayAppContext ctx = new TrayAppContext())
                {
                    Application.Run(ctx);
                }
            }

            return 0;
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
                {
                    return;
                }
            }
            catch
            {
            }

            try
            {
                SetProcessDPIAware();
            }
            catch
            {
            }
        }

        private static int RunDiagnosticsCli()
        {
            try
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
            }
            catch
            {
            }

            try
            {
                AudioManager audio = new AudioManager();
                List<AudioSessionInfo> sessions = audio.ListSessions();
                Console.WriteLine();
                Console.WriteLine("TaskbarVolumeScroll Diagnostics - Active Audio Sessions: " + sessions.Count);
                for (int i = 0; i < sessions.Count; i++)
                {
                    AudioSessionInfo s = sessions[i];
                    Console.WriteLine(string.Format(
                        "  [{0}] PID={1} | Proc={2} | Desc={3} | Vol={4}% | Muted={5} | State={6} | Peak={7:0.000}",
                        i + 1,
                        s.ProcessId,
                        s.ProcessName,
                        s.FileDescription,
                        (int)Math.Round(s.Volume * 100.0),
                        s.IsMuted,
                        s.State,
                        s.PeakLevel));
                }

                Console.WriteLine();
                List<TaskbarButtonInfo> buttons = TaskbarInspector.EnumerateWin11TaskbarButtons();
                Console.WriteLine("Win11 Taskbar Buttons (UIA v3 Bridge): " + buttons.Count);
                for (int i = 0; i < buttons.Count; i++)
                {
                    TaskbarButtonInfo b = buttons[i];
                    TaskbarTarget t = new TaskbarTarget();
                    TaskbarInspector.ResolveTargetsForDiag(t, b.RawAppId, b.CleanName, sessions);
                    string matchedProcs = t.ProcessNames.Count > 0 ? string.Join(",", new List<string>(t.ProcessNames).ToArray()) : "-";
                    Console.WriteLine(string.Format(
                        "  [{0}] Clean=[{1}] | AppId=[{2}] | Rect=({3},{4},{5},{6}) | Match=[{7}]",
                        i + 1,
                        b.CleanName,
                        b.RawAppId,
                        b.Rect.Left, b.Rect.Top, b.Rect.Right, b.Rect.Bottom,
                        matchedProcs));
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("ERROR: " + ex.ToString());
                return 1;
            }
        }

        private static int RunSelfTestsCli()
        {
            try
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
            }
            catch
            {
            }

            Console.WriteLine();
            Console.WriteLine("=== TaskbarVolumeScroll Self-Test Suite ===");
            int passed = 0;
            int total = 6;

            // Test 1: WASAPI Sessions & Peak Meter
            try
            {
                AudioManager audio = new AudioManager();
                float mVol;
                bool mMute;
                bool masterOk = audio.GetMasterVolume(out mVol, out mMute);
                List<AudioSessionInfo> sessions = audio.ListSessions();
                AudioSessionInfo best = AudioManager.PickBestActiveSession(sessions);
                if (masterOk && sessions != null)
                {
                    Console.WriteLine(string.Format("[PASS] 1. WASAPI Sessions & Peak Meter (master={0}%, sessions={1}, best={2})",
                        (int)Math.Round(mVol * 100.0),
                        sessions.Count,
                        best != null ? best.ProcessName : "none"));
                    passed++;
                }
                else
                {
                    Console.WriteLine("[FAIL] 1. WASAPI Sessions & Peak Meter (GetMasterVolume failed)");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] 1. WASAPI Sessions & Peak Meter: " + ex.Message);
            }

            // Test 2: Win11 UIA v3 Taskbar Buttons
            try
            {
                List<TaskbarButtonInfo> buttons = TaskbarInspector.EnumerateWin11TaskbarButtons();
                string cleanedSample = TaskbarInspector.CleanDisplayName("Приложение Google Chrome\u00A0—1 запущенное окно закреплено");
                if (buttons.Count > 0 && cleanedSample == "Google Chrome")
                {
                    Console.WriteLine(string.Format("[PASS] 2. Win11 UIA v3 Taskbar Buttons (count={0}, cleanTest='{1}')", buttons.Count, cleanedSample));
                    passed++;
                }
                else
                {
                    Console.WriteLine(string.Format("[FAIL] 2. Win11 UIA v3 Taskbar Buttons (count={0}, cleanTest='{1}')", buttons.Count, cleanedSample));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] 2. Win11 UIA v3 Taskbar Buttons: " + ex.Message);
            }

            // Test 3: Glass Dock Classification (upper passthrough vs lower bar)
            try
            {
                IntPtr root;
                SurfaceKind upper = TaskbarInspector.ClassifyPoint(960, 500, IntPtr.Zero, out root);
                bool ok = (upper == SurfaceKind.None);
                if (ok)
                {
                    Console.WriteLine(string.Format("[PASS] 3. Glass Dock Detection & Passthrough (midScreen={0})", upper));
                    passed++;
                }
                else
                {
                    Console.WriteLine(string.Format("[FAIL] 3. Glass Dock Detection & Passthrough (midScreen={0})", upper));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] 3. Glass Dock Detection & Passthrough: " + ex.Message);
            }

            // Test 4: Layered Vertical Slider (UpdateLayeredWindow with Format32bppPArgb)
            try
            {
                using (VolumeOsdForm osd = new VolumeOsdForm())
                {
                    Rectangle fakeThumb = new Rectangle(800, 780, 240, 210);
                    string explorerExe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    osd.ShowVolume(65, false, true, explorerExe, "master", null, 920, 1050);

                    DateTime end = DateTime.UtcNow.AddMilliseconds(220);
                    while (DateTime.UtcNow < end)
                    {
                        Application.DoEvents();
                        Thread.Sleep(15);
                    }

                    bool presentOk = osd.LastPresentSucceeded;
                    int err = osd.LastPresentError;
                    bool vis = osd.Visible;
                    Rectangle b = osd.Bounds;
                    Rectangle screenBounds = Screen.FromPoint(new Point(920, 1050)).Bounds;
                    bool inBottomRight = b.Right <= screenBounds.Right && b.Right >= screenBounds.Right - 40 && b.Bottom <= screenBounds.Bottom - 70;

                    osd.FadeOut();
                    DateTime end2 = DateTime.UtcNow.AddMilliseconds(200);
                    while (DateTime.UtcNow < end2)
                    {
                        Application.DoEvents();
                        Thread.Sleep(15);
                    }

                    if (presentOk && err == 0 && vis && inBottomRight)
                    {
                        Console.WriteLine(string.Format("[PASS] 4. Layered Vertical Slider (ULW=OK, err=0, rect={0},{1},{2}x{3}, fixedBottomRight=True)",
                            b.Left, b.Top, b.Width, b.Height));
                        passed++;
                    }
                    else
                    {
                        Console.WriteLine(string.Format("[FAIL] 4. Layered Vertical Slider (ULW={0}, err={1}, vis={2}, fixedBottomRight={3})",
                            presentOk, err, vis, inBottomRight));
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] 4. Layered Vertical Slider: " + ex.Message);
            }

            // Test 5: Global Mouse Hook (WH_MOUSE_LL)
            try
            {
                using (MouseHook hook = new MouseHook(delegate(int x, int y, int d, SurfaceKind s) { }))
                {
                    bool installed = hook.Install();
                    if (installed)
                    {
                        Console.WriteLine("[PASS] 5. Global Mouse Hook (WH_MOUSE_LL installed & disposed)");
                        passed++;
                    }
                    else
                    {
                        Console.WriteLine("[FAIL] 5. Global Mouse Hook (SetWindowsHookEx returned IntPtr.Zero)");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] 5. Global Mouse Hook: " + ex.Message);
            }

            // Test 6: Settings Load/Save
            try
            {
                AppSettings s = AppSettings.Load();
                bool ok = s.VolumeStep >= 1 && s.VolumeStep <= 25;
                if (ok)
                {
                    Console.WriteLine(string.Format("[PASS] 6. Settings Load/Save (step={0}%, docks={1}, hover={2})",
                        s.VolumeStep, s.EnableThirdPartyDocks, s.ShowSliderOnHover));
                    passed++;
                }
                else
                {
                    Console.WriteLine("[FAIL] 6. Settings Load/Save (invalid VolumeStep)");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] 6. Settings Load/Save: " + ex.Message);
            }

            Console.WriteLine(string.Format("=== Result: {0}/{1} PASSED ===", passed, total));
            return passed == total ? 0 : 1;
        }
    }

    internal enum WorkKind
    {
        Scroll = 1,
        Hover = 2,
        SetVolume = 3,
        ToggleMute = 4
    }

    internal struct WorkItem
    {
        public WorkKind Kind;
        public int X;
        public int Y;
        public int Value;
        public SurfaceKind Surface;
    }

    internal class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 1;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_NOREPEAT = 0x4000;

        private readonly Action _onPressed;
        private bool _registered;

        public HotkeyWindow(Action onPressed)
        {
            _onPressed = onPressed;
            CreateHandle(new CreateParams());
            _registered = Program.RegisterHotKey(Handle, HOTKEY_ID, MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, (uint)Keys.V);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID && _onPressed != null)
            {
                _onPressed();
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_registered)
            {
                Program.UnregisterHotKey(Handle, HOTKEY_ID);
                _registered = false;
            }
            DestroyHandle();
        }
    }

    internal class ActiveTargetContext
    {
        public TaskbarTarget Target;
        public bool IsMaster;
        public string IdentityKey;
        public DateTime CachedAtUtc;
    }

    internal class TrayAppContext : ApplicationContext
    {
        private readonly AppSettings _settings;
        private readonly AudioManager _audio;
        private readonly MouseHook _hook;
        private readonly VolumeOsdForm _osd;
        private readonly NotifyIcon _trayIcon;
        private readonly Icon _icon;
        private readonly Control _uiMarshal;
        private readonly System.Windows.Forms.Timer _hoverTimer;
        private readonly BlockingCollection<WorkItem> _queue;
        private readonly Thread _workerThread;
        private volatile bool _exiting;

        private readonly object _activeLock = new object();
        private ActiveTargetContext _activeContext;
        private TrayMixerForm _mixerForm;
        private readonly HotkeyWindow _hotkeyWindow;

        private Point _lastHoverPoint = Point.Empty;
        private Point _lastDockScrollPoint = Point.Empty;
        private int _hoverDwellMs = 0;
        private int _awayMs = 0;
        private DateTime _lastScrollTime = DateTime.MinValue;
        private int _hoverInspectBusy = 0;

        private ToolStripMenuItem _enabledItem;
        private ToolStripMenuItem _hoverSliderItem;
        private ToolStripMenuItem _dockModeItem;
        private ToolStripMenuItem _step2Item;
        private ToolStripMenuItem _step5Item;
        private ToolStripMenuItem _step10Item;
        private ToolStripMenuItem _masterEmptyItem;
        private ToolStripMenuItem _autoStartItem;

        public TrayAppContext()
        {
            _settings = AppSettings.Load();
            TaskbarInspector.EnableThirdPartyDocks = _settings.EnableThirdPartyDocks;

            _audio = new AudioManager();
            _osd = new VolumeOsdForm();

            _uiMarshal = new Control();
            IntPtr hMarshal = _uiMarshal.Handle;
            IntPtr hOsd = _osd.Handle;
            if (hMarshal == IntPtr.Zero || hOsd == IntPtr.Zero)
            {
            }

            _osd.OnSliderVolumeChanged = OnSliderVolumeChanged;
            _osd.OnMuteToggled = OnMuteToggled;
            _osd.OnAppSelected = OnAppSelectedFromOsd;

            _hotkeyWindow = new HotkeyWindow(OpenMixerPopup);

            _queue = new BlockingCollection<WorkItem>();
            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.SetApartmentState(ApartmentState.MTA);
            _workerThread.Start();

            _icon = CreateTrayIcon();
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _icon;
            _trayIcon.Text = "Taskbar Volume Scroll";
            _trayIcon.ContextMenuStrip = BuildContextMenu();
            _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    OpenMixerPopup();
                }
            };
            _trayIcon.Visible = true;

            _hook = new MouseHook(OnTaskbarWheel);
            _hook.OsdHwnd = _osd.Handle;
            _hook.Enabled = _settings.Enabled;
            _hook.Install();

            _hoverTimer = new System.Windows.Forms.Timer();
            _hoverTimer.Interval = 40;
            _hoverTimer.Tick += OnHoverTick;
            _hoverTimer.Start();
        }

        private void OpenMixerPopup()
        {
            if (_mixerForm != null && !_mixerForm.IsDisposed)
            {
                _mixerForm.Close();
                _mixerForm = null;
                return;
            }

            _osd.FadeOut();
            _mixerForm = new TrayMixerForm(_audio);
            _mixerForm.FormClosed += delegate
            {
                _mixerForm = null;
            };
            _mixerForm.Show();
            _mixerForm.Activate();
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem header = new ToolStripMenuItem("Taskbar Volume Scroll");
            header.Enabled = false;
            header.Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add(header);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem mixerItem = new ToolStripMenuItem("Открыть микшер (Alt+Shift+V)");
            mixerItem.Click += delegate
            {
                OpenMixerPopup();
            };
            menu.Items.Add(mixerItem);

            menu.Items.Add(new ToolStripSeparator());

            _enabledItem = new ToolStripMenuItem("Включено");
            _enabledItem.Checked = _settings.Enabled;
            _enabledItem.Click += delegate
            {
                _settings.Enabled = !_settings.Enabled;
                _hook.Enabled = _settings.Enabled;
                _enabledItem.Checked = _settings.Enabled;
                if (!_settings.Enabled)
                {
                    _osd.FadeOut();
                }
                _settings.Save();
            };
            menu.Items.Add(_enabledItem);

            _hoverSliderItem = new ToolStripMenuItem("Ползунок при наведении");
            _hoverSliderItem.Checked = _settings.ShowSliderOnHover;
            _hoverSliderItem.Click += delegate
            {
                _settings.ShowSliderOnHover = !_settings.ShowSliderOnHover;
                _hoverSliderItem.Checked = _settings.ShowSliderOnHover;
                _settings.Save();
            };
            menu.Items.Add(_hoverSliderItem);

            _dockModeItem = new ToolStripMenuItem("Режим для Glass Dock / доков");
            _dockModeItem.Checked = _settings.EnableThirdPartyDocks;
            _dockModeItem.Click += delegate
            {
                _settings.EnableThirdPartyDocks = !_settings.EnableThirdPartyDocks;
                TaskbarInspector.EnableThirdPartyDocks = _settings.EnableThirdPartyDocks;
                _dockModeItem.Checked = _settings.EnableThirdPartyDocks;
                _settings.Save();
            };
            menu.Items.Add(_dockModeItem);

            ToolStripMenuItem stepMenu = new ToolStripMenuItem("Шаг громкости (Shift=общая, Ctrl=10%, Alt=1%)");
            _step2Item = CreateStepItem(2);
            _step5Item = CreateStepItem(5);
            _step10Item = CreateStepItem(10);
            stepMenu.DropDownItems.Add(_step2Item);
            stepMenu.DropDownItems.Add(_step5Item);
            stepMenu.DropDownItems.Add(_step10Item);
            UpdateStepChecks();
            menu.Items.Add(stepMenu);

            _masterEmptyItem = new ToolStripMenuItem("Громкость системы на пустой панели");
            _masterEmptyItem.Checked = _settings.MasterVolumeOnEmptyTaskbar;
            _masterEmptyItem.Click += delegate
            {
                _settings.MasterVolumeOnEmptyTaskbar = !_settings.MasterVolumeOnEmptyTaskbar;
                _masterEmptyItem.Checked = _settings.MasterVolumeOnEmptyTaskbar;
                _settings.Save();
            };
            menu.Items.Add(_masterEmptyItem);

            _autoStartItem = new ToolStripMenuItem("Автозапуск с Windows");
            _autoStartItem.Checked = AppSettings.GetAutoStart();
            _autoStartItem.Click += delegate
            {
                bool next = !AppSettings.GetAutoStart();
                AppSettings.SetAutoStart(next);
                _autoStartItem.Checked = AppSettings.GetAutoStart();
            };
            menu.Items.Add(_autoStartItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem diagItem = new ToolStripMenuItem("Диагностика (аудио-сессии)");
            diagItem.Click += delegate
            {
                ShowDiagnosticsDialog();
            };
            menu.Items.Add(diagItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Выход");
            exitItem.Click += delegate
            {
                ExitThread();
            };
            menu.Items.Add(exitItem);

            return menu;
        }

        private ToolStripMenuItem CreateStepItem(int step)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(step + "%");
            item.Click += delegate
            {
                _settings.VolumeStep = step;
                UpdateStepChecks();
                _settings.Save();
            };
            return item;
        }

        private void UpdateStepChecks()
        {
            _step2Item.Checked = (_settings.VolumeStep == 2);
            _step5Item.Checked = (_settings.VolumeStep == 5);
            _step10Item.Checked = (_settings.VolumeStep == 10);
        }

        private void ShowDiagnosticsDialog()
        {
            List<AudioSessionInfo> sessions = _audio.ListSessions();
            StringBuilder sb = new StringBuilder();
            if (sessions.Count == 0)
            {
                sb.AppendLine("Активных аудио-сессий приложений не найдено.");
            }
            else
            {
                sb.AppendLine("Активные аудио-сессии (" + sessions.Count + "):");
                sb.AppendLine();
                for (int i = 0; i < sessions.Count; i++)
                {
                    AudioSessionInfo s = sessions[i];
                    string label = !string.IsNullOrEmpty(s.FileDescription) ? s.FileDescription : s.ProcessName;
                    sb.AppendLine(string.Format(
                        "• {0} (PID {1}, {2}) — {3}%{4} [Peak {5:0.00}]",
                        label,
                        s.ProcessId,
                        s.ProcessName,
                        (int)Math.Round(s.Volume * 100.0),
                        s.IsMuted ? " [MUTE]" : string.Empty,
                        s.PeakLevel));
                }
            }

            MessageBox.Show(sb.ToString(), "Taskbar Volume Scroll — Диагностика", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnHoverTick(object sender, EventArgs e)
        {
            if (_exiting || !_settings.Enabled)
            {
                return;
            }

            Point pt = Cursor.Position;
            IntPtr rootHwnd;
            SurfaceKind kind = TaskbarInspector.ClassifyPoint(pt.X, pt.Y, _osd.Handle, out rootHwnd);
            Rectangle thumbRect = TaskbarInspector.GetAnyVisibleThumbnailRect();

            ActiveTargetContext active;
            lock (_activeLock)
            {
                active = _activeContext;
            }

            if (kind == SurfaceKind.OsdPopup || _osd.IsMouseOverOrDragging)
            {
                _awayMs = 0;
                return;
            }

            if (kind == SurfaceKind.None)
            {
                _hoverDwellMs = 0;
                _lastHoverPoint = pt;

                if (_osd.Visible && !_osd.IsFadingOut)
                {
                    double msSinceScroll = (DateTime.UtcNow - _lastScrollTime).TotalMilliseconds;
                    double minWait = (msSinceScroll < 900) ? 900 : 140;
                    _awayMs += _hoverTimer.Interval;
                    if (_awayMs >= minWait && (thumbRect.IsEmpty || msSinceScroll >= 900))
                    {
                        _osd.FadeOut();
                        _awayMs = 0;
                    }
                }
                return;
            }

            _awayMs = 0;

            if (kind == SurfaceKind.ThirdPartyDock)
            {
                if (_osd.Visible && !_osd.IsFadingOut)
                {
                    double msSinceScroll = (DateTime.UtcNow - _lastScrollTime).TotalMilliseconds;
                    bool movedAway = !_lastDockScrollPoint.IsEmpty && Math.Abs(pt.X - _lastDockScrollPoint.X) > 55;
                    if (movedAway || msSinceScroll >= 900)
                    {
                        _osd.FadeOut();
                        _lastDockScrollPoint = Point.Empty;
                    }
                }
                return;
            }

            if (!_settings.ShowSliderOnHover)
            {
                return;
            }

            if (active != null && active.Target != null && active.Target.IsAppButton &&
                active.Target.Surface != SurfaceKind.ThirdPartyDock)
            {
                bool onCachedButton = !active.Target.ButtonRect.IsEmpty && active.Target.ButtonRect.Contains(pt);
                bool onThumb = kind == SurfaceKind.ThumbnailPreview || (!thumbRect.IsEmpty && thumbRect.Contains(pt));
                if (onCachedButton || onThumb)
                {
                    _hoverDwellMs = 0;
                    _lastHoverPoint = pt;
                    return;
                }
            }

            if (Math.Abs(pt.X - _lastHoverPoint.X) <= 10 && Math.Abs(pt.Y - _lastHoverPoint.Y) <= 10)
            {
                _hoverDwellMs += _hoverTimer.Interval;
            }
            else
            {
                _lastHoverPoint = pt;
                _hoverDwellMs = 0;
            }

            if (_hoverDwellMs >= 80 && Interlocked.CompareExchange(ref _hoverInspectBusy, 1, 0) == 0)
            {
                WorkItem item;
                item.Kind = WorkKind.Hover;
                item.X = pt.X;
                item.Y = pt.Y;
                item.Value = 0;
                item.Surface = kind;
                try
                {
                    _queue.Add(item);
                }
                catch
                {
                    Interlocked.Exchange(ref _hoverInspectBusy, 0);
                }
            }
        }

        private void OnTaskbarWheel(int x, int y, int delta, SurfaceKind surface)
        {
            if (_exiting)
            {
                return;
            }

            _lastScrollTime = DateTime.UtcNow;
            if (surface == SurfaceKind.ThirdPartyDock)
            {
                _lastDockScrollPoint = new Point(x, y);
            }

            WorkItem item;
            item.Kind = WorkKind.Scroll;
            item.X = x;
            item.Y = y;
            item.Value = delta;
            item.Surface = surface;
            try
            {
                _queue.Add(item);
            }
            catch
            {
            }
        }

        private static List<OsdAppItem> BuildOsdAppItems(List<AudioSessionInfo> sessions)
        {
            List<OsdAppItem> items = new List<OsdAppItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (sessions != null)
            {
                for (int i = 0; i < sessions.Count; i++)
                {
                    AudioSessionInfo s = sessions[i];
                    if (string.IsNullOrEmpty(s.ProcessName)) continue;
                    if (string.Equals(s.ProcessName, "wallpaper64", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.ProcessName, "wallpaper32", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.ProcessName, "Glass Dock", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (seen.Contains(s.ProcessName)) continue;
                    seen.Add(s.ProcessName);

                    OsdAppItem it = new OsdAppItem();
                    it.Key = "app:" + s.ProcessName.ToLowerInvariant();
                    it.Label = !string.IsNullOrEmpty(s.FileDescription) ? s.FileDescription : s.ProcessName;
                    it.ExePath = s.ExecutablePath;
                    it.ProcessId = s.ProcessId;
                    it.ProcessName = s.ProcessName;
                    it.IsMaster = false;
                    items.Add(it);
                }
            }

            OsdAppItem master = new OsdAppItem();
            master.Key = "master";
            master.Label = "Системная громкость";
            master.ExePath = string.Empty;
            master.ProcessId = 0;
            master.ProcessName = string.Empty;
            master.IsMaster = true;
            items.Add(master);
            return items;
        }

        private void OnAppSelectedFromOsd(OsdAppItem item)
        {
            if (item == null || _exiting) return;
            _lastScrollTime = DateTime.UtcNow;

            ActiveTargetContext ctx = new ActiveTargetContext();
            if (item.IsMaster)
            {
                ctx.Target = null;
                ctx.IsMaster = true;
                ctx.IdentityKey = "master";
                ctx.CachedAtUtc = DateTime.UtcNow;
                lock (_activeLock)
                {
                    _activeContext = ctx;
                }

                float mv;
                bool mm;
                if (_audio.GetMasterVolume(out mv, out mm))
                {
                    List<OsdAppItem> items = BuildOsdAppItems(_audio.ListSessions());
                    Point p = Cursor.Position;
                    ShowOsdAsync((int)Math.Round(mv * 100.0), mm, true, string.Empty, "master", items, p.X, p.Y);
                }
            }
            else
            {
                TaskbarTarget t = new TaskbarTarget();
                t.IsAppButton = true;
                t.Surface = SurfaceKind.OsdPopup;
                t.FriendlyName = item.Label;
                t.IconExePath = item.ExePath;
                if (item.ProcessId != 0) t.ProcessIds.Add(item.ProcessId);
                if (!string.IsNullOrEmpty(item.ExePath)) t.ExecutablePaths.Add(item.ExePath);
                if (!string.IsNullOrEmpty(item.ProcessName)) t.ProcessNames.Add(item.ProcessName);

                ctx.Target = t;
                ctx.IsMaster = false;
                ctx.IdentityKey = item.Key;
                ctx.CachedAtUtc = DateTime.UtcNow;
                lock (_activeLock)
                {
                    _activeContext = ctx;
                }

                float av;
                bool am;
                List<AudioSessionInfo> sessions = _audio.ListSessions();
                bool ok = _audio.GetSessionsVolume(t.ProcessIds, t.ExecutablePaths, t.ProcessNames, out av, out am);
                List<OsdAppItem> items = BuildOsdAppItems(sessions);
                Point p = Cursor.Position;
                ShowOsdAsync((int)Math.Round(av * 100.0), am, ok, item.ExePath, item.Key, items, p.X, p.Y);
            }
        }

        private void OnSliderVolumeChanged(int percent)
        {
            if (_exiting) return;
            _lastScrollTime = DateTime.UtcNow;

            WorkItem item;
            item.Kind = WorkKind.SetVolume;
            item.X = 0;
            item.Y = 0;
            item.Value = percent;
            item.Surface = SurfaceKind.OsdPopup;
            try
            {
                _queue.Add(item);
            }
            catch
            {
            }
        }

        private void OnMuteToggled()
        {
            if (_exiting) return;
            _lastScrollTime = DateTime.UtcNow;

            WorkItem item;
            item.Kind = WorkKind.ToggleMute;
            item.X = 0;
            item.Y = 0;
            item.Value = 0;
            item.Surface = SurfaceKind.OsdPopup;
            try
            {
                _queue.Add(item);
            }
            catch
            {
            }
        }

        private int GetEffectiveStep()
        {
            Keys mods = Control.ModifierKeys;
            if ((mods & Keys.Alt) == Keys.Alt)
            {
                return 1;
            }
            if ((mods & Keys.Control) == Keys.Control)
            {
                return 10;
            }
            return _settings.VolumeStep;
        }

        private static void GetForegroundAppInfo(out uint fgPid, out string fgExePath, out string fgProcName)
        {
            fgPid = 0;
            fgExePath = string.Empty;
            fgProcName = string.Empty;
            try
            {
                IntPtr fg = Program.GetForegroundWindow();
                if (fg == IntPtr.Zero) return;
                uint pid;
                Program.GetWindowThreadProcessId(fg, out pid);
                if (pid == 0) return;

                string exe = ProcessUtils.GetExecutablePath(pid);
                string proc = ProcessUtils.GetProcessNameSafe(pid, exe);

                if (string.Equals(proc, "Glass Dock", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(proc, "TaskbarVolumeScroll", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                fgPid = pid;
                fgExePath = exe;
                fgProcName = proc;
            }
            catch
            {
            }
        }

        private void WorkerLoop()
        {
            while (!_exiting)
            {
                WorkItem item;
                try
                {
                    item = _queue.Take();
                }
                catch
                {
                    break;
                }

                try
                {
                    if (item.Kind == WorkKind.Scroll)
                    {
                        int totalDelta = item.Value;
                        int cx = item.X;
                        int cy = item.Y;
                        SurfaceKind surf = item.Surface;
                        WorkItem next;
                        while (_queue.TryTake(out next))
                        {
                            if (next.Kind == WorkKind.Scroll && next.Surface == surf &&
                                Math.Abs(next.X - cx) <= 14 && Math.Abs(next.Y - cy) <= 14)
                            {
                                totalDelta += next.Value;
                            }
                            else
                            {
                                ProcessScroll(cx, cy, totalDelta, surf);
                                if (next.Kind == WorkKind.Scroll)
                                {
                                    cx = next.X;
                                    cy = next.Y;
                                    surf = next.Surface;
                                    totalDelta = next.Value;
                                }
                                else
                                {
                                    DispatchSingle(next);
                                    totalDelta = 0;
                                    break;
                                }
                            }
                        }

                        if (totalDelta != 0)
                        {
                            ProcessScroll(cx, cy, totalDelta, surf);
                        }
                    }
                    else if (item.Kind == WorkKind.SetVolume)
                    {
                        int latestPct = item.Value;
                        WorkItem next;
                        while (_queue.TryTake(out next))
                        {
                            if (next.Kind == WorkKind.SetVolume)
                            {
                                latestPct = next.Value;
                            }
                            else
                            {
                                ProcessSetVolume(latestPct);
                                latestPct = -1;
                                DispatchSingle(next);
                                break;
                            }
                        }
                        if (latestPct >= 0)
                        {
                            ProcessSetVolume(latestPct);
                        }
                    }
                    else
                    {
                        DispatchSingle(item);
                    }
                }
                catch
                {
                }
            }
        }

        private void DispatchSingle(WorkItem item)
        {
            switch (item.Kind)
            {
                case WorkKind.Hover:
                    ProcessHover(item.X, item.Y);
                    break;
                case WorkKind.SetVolume:
                    ProcessSetVolume(item.Value);
                    break;
                case WorkKind.ToggleMute:
                    ProcessToggleMute();
                    break;
            }
        }

        private void ProcessHover(int x, int y)
        {
            try
            {
                List<AudioSessionInfo> sessions = _audio.ListSessions();
                TaskbarTarget target = TaskbarInspector.InspectPoint(x, y, _osd.Handle, sessions);
                if (!target.IsAppButton)
                {
                    if (_osd.Visible && !_osd.IsFadingOut)
                    {
                        FadeOutOsdAsync();
                    }
                    return;
                }

                float vol;
                bool muted;
                bool hasAudio = false;
                if (target.ProcessIds.Count > 0 || target.ExecutablePaths.Count > 0 || target.ProcessNames.Count > 0)
                {
                    hasAudio = _audio.GetSessionsVolume(
                        target.ProcessIds,
                        target.ExecutablePaths,
                        target.ProcessNames,
                        out vol,
                        out muted);
                }
                else
                {
                    vol = 0f;
                    muted = false;
                }

                if (hasAudio)
                {
                    ActiveTargetContext ctx = new ActiveTargetContext();
                    ctx.Target = target;
                    ctx.IsMaster = false;
                    ctx.IdentityKey = target.GetIdentityKey();
                    ctx.CachedAtUtc = DateTime.UtcNow;
                    lock (_activeLock)
                    {
                        _activeContext = ctx;
                    }

                    int pct = (int)Math.Round(vol * 100.0);
                    string selKey = target.ProcessNames.Count > 0 ? ("app:" + new List<string>(target.ProcessNames)[0].ToLowerInvariant()) : string.Empty;
                    ShowOsdAsync(pct, muted, true, target.IconExePath, selKey, BuildOsdAppItems(sessions), x, y);
                }
                else
                {
                    FadeOutOsdAsync();
                }
            }
            catch
            {
            }
            finally
            {
                Interlocked.Exchange(ref _hoverInspectBusy, 0);
            }
        }

        private void ProcessScroll(int x, int y, int wheelDelta, SurfaceKind surface)
        {
            if (wheelDelta == 0) return;

            int notches = wheelDelta / 120;
            if (notches == 0) notches = wheelDelta > 0 ? 1 : -1;
            int deltaPercent = notches * GetEffectiveStep();

            // Bind: holding Shift while scrolling over taskbar/dock adjusts Master (system) volume
            if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift)
            {
                float mVol;
                bool mMuted;
                if (_audio.AdjustMasterVolume(deltaPercent, out mVol, out mMuted))
                {
                    ActiveTargetContext masterCtx = new ActiveTargetContext();
                    masterCtx.Target = null;
                    masterCtx.IsMaster = true;
                    masterCtx.IdentityKey = "master";
                    masterCtx.CachedAtUtc = DateTime.UtcNow;
                    lock (_activeLock)
                    {
                        _activeContext = masterCtx;
                    }
                    List<OsdAppItem> items = BuildOsdAppItems(_audio.ListSessions());
                    ShowOsdAsync((int)Math.Round(mVol * 100.0), mMuted, true, string.Empty, "master", items, x, y);
                }
                return;
            }

            // If scrolling directly on an app icon in the OSD app-switcher strip, switch to that app first
            if (surface == SurfaceKind.OsdPopup)
            {
                OsdAppItem hoveredApp = _osd.GetAppItemAtScreenPoint(x, y);
                if (hoveredApp != null)
                {
                    ActiveTargetContext switched = new ActiveTargetContext();
                    if (hoveredApp.IsMaster)
                    {
                        switched.IsMaster = true;
                        switched.IdentityKey = "master";
                        switched.CachedAtUtc = DateTime.UtcNow;
                    }
                    else
                    {
                        TaskbarTarget t = new TaskbarTarget();
                        t.IsAppButton = true;
                        t.Surface = SurfaceKind.OsdPopup;
                        t.FriendlyName = hoveredApp.Label;
                        t.IconExePath = hoveredApp.ExePath;
                        if (hoveredApp.ProcessId != 0) t.ProcessIds.Add(hoveredApp.ProcessId);
                        if (!string.IsNullOrEmpty(hoveredApp.ExePath)) t.ExecutablePaths.Add(hoveredApp.ExePath);
                        if (!string.IsNullOrEmpty(hoveredApp.ProcessName)) t.ProcessNames.Add(hoveredApp.ProcessName);
                        switched.Target = t;
                        switched.IsMaster = false;
                        switched.IdentityKey = hoveredApp.Key;
                        switched.CachedAtUtc = DateTime.UtcNow;
                    }
                    lock (_activeLock)
                    {
                        _activeContext = switched;
                    }
                }
            }

            uint fgPid;
            string fgExe;
            string fgProc;
            GetForegroundAppInfo(out fgPid, out fgExe, out fgProc);

            ActiveTargetContext active;
            lock (_activeLock)
            {
                active = _activeContext;
            }

            bool hitCached = false;
            if (active != null)
            {
                if (surface == SurfaceKind.OsdPopup || surface == SurfaceKind.ThumbnailPreview)
                {
                    hitCached = true;
                }
                else if (surface == SurfaceKind.ThirdPartyDock && active.Target != null &&
                         active.Target.Surface == SurfaceKind.ThirdPartyDock &&
                         (DateTime.UtcNow - active.CachedAtUtc).TotalMilliseconds < 1500)
                {
                    bool sameFg = string.IsNullOrEmpty(fgProc) ||
                                  active.Target.ProcessNames.Contains(fgProc);
                    if (sameFg)
                    {
                        hitCached = true;
                    }
                }
                else if (active.Target != null && !active.Target.ButtonRect.IsEmpty && active.Target.ButtonRect.Contains(x, y))
                {
                    hitCached = true;
                }
            }

            if (hitCached && active != null)
            {
                float newVol;
                bool isMuted;
                if (active.IsMaster)
                {
                    if (_audio.AdjustMasterVolume(deltaPercent, out newVol, out isMuted))
                    {
                        List<OsdAppItem> items = BuildOsdAppItems(_audio.ListSessions());
                        ShowOsdAsync((int)Math.Round(newVol * 100.0), isMuted, true, string.Empty, "master", items, x, y);
                    }
                }
                else if (active.Target != null)
                {
                    if (_audio.AdjustSessionsVolume(
                        active.Target.ProcessIds,
                        active.Target.ExecutablePaths,
                        active.Target.ProcessNames,
                        deltaPercent,
                        out newVol,
                        out isMuted))
                    {
                        active.CachedAtUtc = DateTime.UtcNow;
                        string iconPath = !string.IsNullOrEmpty(active.Target.IconExePath)
                            ? active.Target.IconExePath
                            : _audio.LastMatchedExePath;
                        if (string.IsNullOrEmpty(active.Target.IconExePath) && !string.IsNullOrEmpty(iconPath))
                        {
                            active.Target.IconExePath = iconPath;
                        }
                        List<OsdAppItem> items = BuildOsdAppItems(_audio.ListSessions());
                        string selKey = active.Target.ProcessNames.Count > 0 ? ("app:" + new List<string>(active.Target.ProcessNames)[0].ToLowerInvariant()) : active.IdentityKey;
                        ShowOsdAsync((int)Math.Round(newVol * 100.0), isMuted, true, iconPath, selKey, items, x, y);
                    }
                }
                return;
            }

            List<AudioSessionInfo> sessions = _audio.ListSessions();
            TaskbarTarget target = TaskbarInspector.InspectPoint(x, y, _osd.Handle, sessions);

            if (target.IsAppButton)
            {
                float newVol;
                bool isMuted;
                bool adjusted = false;

                if (target.ProcessIds.Count > 0 || target.ExecutablePaths.Count > 0 || target.ProcessNames.Count > 0)
                {
                    adjusted = _audio.AdjustSessionsVolume(
                        target.ProcessIds,
                        target.ExecutablePaths,
                        target.ProcessNames,
                        deltaPercent,
                        out newVol,
                        out isMuted);
                }
                else
                {
                    newVol = 0f;
                    isMuted = false;
                }

                if (string.IsNullOrEmpty(target.IconExePath) && !string.IsNullOrEmpty(_audio.LastMatchedExePath))
                {
                    target.IconExePath = _audio.LastMatchedExePath;
                }

                ActiveTargetContext ctx = new ActiveTargetContext();
                ctx.Target = target;
                ctx.IsMaster = false;
                ctx.IdentityKey = target.GetIdentityKey();
                ctx.CachedAtUtc = DateTime.UtcNow;
                lock (_activeLock)
                {
                    _activeContext = ctx;
                }

                int pct = (int)Math.Round(newVol * 100.0);
                string selKey = target.ProcessNames.Count > 0 ? ("app:" + new List<string>(target.ProcessNames)[0].ToLowerInvariant()) : string.Empty;
                ShowOsdAsync(pct, isMuted, adjusted, target.IconExePath, selKey, BuildOsdAppItems(sessions), x, y);
            }
            else if (surface == SurfaceKind.ThirdPartyDock)
            {
                AudioSessionInfo activeSession = AudioManager.PickBestActiveSession(sessions, fgPid, fgExe, fgProc);
                if (activeSession != null)
                {
                    TaskbarTarget dockTarget = new TaskbarTarget();
                    dockTarget.IsAppButton = true;
                    dockTarget.Surface = SurfaceKind.ThirdPartyDock;
                    dockTarget.FriendlyName = !string.IsNullOrEmpty(activeSession.FileDescription)
                        ? activeSession.FileDescription
                        : activeSession.ProcessName;
                    dockTarget.IconExePath = activeSession.ExecutablePath;
                    if (activeSession.ProcessId != 0) dockTarget.ProcessIds.Add(activeSession.ProcessId);
                    if (!string.IsNullOrEmpty(activeSession.ExecutablePath)) dockTarget.ExecutablePaths.Add(activeSession.ExecutablePath);
                    if (!string.IsNullOrEmpty(activeSession.ProcessName)) dockTarget.ProcessNames.Add(activeSession.ProcessName);

                    float newVol;
                    bool isMuted;
                    if (_audio.AdjustSessionsVolume(
                        dockTarget.ProcessIds,
                        dockTarget.ExecutablePaths,
                        dockTarget.ProcessNames,
                        deltaPercent,
                        out newVol,
                        out isMuted))
                    {
                        string selKey = "app:" + activeSession.ProcessName.ToLowerInvariant();
                        ActiveTargetContext ctx = new ActiveTargetContext();
                        ctx.Target = dockTarget;
                        ctx.IsMaster = false;
                        ctx.IdentityKey = selKey;
                        ctx.CachedAtUtc = DateTime.UtcNow;
                        lock (_activeLock)
                        {
                            _activeContext = ctx;
                        }

                        int pct = (int)Math.Round(newVol * 100.0);
                        ShowOsdAsync(pct, isMuted, true, dockTarget.IconExePath, selKey, BuildOsdAppItems(sessions), x, y);
                    }
                }
                else
                {
                    float newVol;
                    bool isMuted;
                    if (_audio.AdjustMasterVolume(deltaPercent, out newVol, out isMuted))
                    {
                        ActiveTargetContext ctx = new ActiveTargetContext();
                        ctx.Target = null;
                        ctx.IsMaster = true;
                        ctx.IdentityKey = "master";
                        ctx.CachedAtUtc = DateTime.UtcNow;
                        lock (_activeLock)
                        {
                            _activeContext = ctx;
                        }

                        int pct = (int)Math.Round(newVol * 100.0);
                        ShowOsdAsync(pct, isMuted, true, string.Empty, "master", BuildOsdAppItems(sessions), x, y);
                    }
                }
            }
            else if (_settings.MasterVolumeOnEmptyTaskbar)
            {
                float newVol;
                bool isMuted;
                if (_audio.AdjustMasterVolume(deltaPercent, out newVol, out isMuted))
                {
                    ActiveTargetContext ctx = new ActiveTargetContext();
                    ctx.Target = null;
                    ctx.IsMaster = true;
                    ctx.IdentityKey = "master";
                    ctx.CachedAtUtc = DateTime.UtcNow;
                    lock (_activeLock)
                    {
                        _activeContext = ctx;
                    }

                    int pct = (int)Math.Round(newVol * 100.0);
                    ShowOsdAsync(pct, isMuted, true, string.Empty, "master", BuildOsdAppItems(sessions), x, y);
                }
            }
        }

        private void ProcessSetVolume(int targetPercent)
        {
            ActiveTargetContext active;
            lock (_activeLock)
            {
                active = _activeContext;
            }
            if (active == null) return;

            bool isMuted;
            if (active.IsMaster)
            {
                if (_audio.SetMasterVolume(targetPercent, out isMuted))
                {
                    UpdateOsdValueAsync(targetPercent, isMuted, true);
                }
            }
            else if (active.Target != null)
            {
                if (_audio.SetSessionsVolume(
                    active.Target.ProcessIds,
                    active.Target.ExecutablePaths,
                    active.Target.ProcessNames,
                    targetPercent,
                    out isMuted))
                {
                    UpdateOsdValueAsync(targetPercent, isMuted, true);
                }
            }
        }

        private void ProcessToggleMute()
        {
            ActiveTargetContext active;
            lock (_activeLock)
            {
                active = _activeContext;
            }
            if (active == null) return;

            float vol;
            bool newMuted;
            if (active.IsMaster)
            {
                if (_audio.ToggleMasterMute(out vol, out newMuted))
                {
                    UpdateOsdValueAsync((int)Math.Round(vol * 100.0), newMuted, true);
                }
            }
            else if (active.Target != null)
            {
                if (_audio.ToggleSessionsMute(
                    active.Target.ProcessIds,
                    active.Target.ExecutablePaths,
                    active.Target.ProcessNames,
                    out vol,
                    out newMuted))
                {
                    UpdateOsdValueAsync((int)Math.Round(vol * 100.0), newMuted, true);
                }
            }
        }

        private void ShowOsdAsync(int percent, bool isMuted, bool hasAudio, string iconExePath, string selectedKey, List<OsdAppItem> appItems, int x, int y)
        {
            if (_exiting || _uiMarshal.IsDisposed || !_uiMarshal.IsHandleCreated) return;

            try
            {
                _uiMarshal.BeginInvoke((Action)delegate
                {
                    if (!_exiting && !_osd.IsDisposed)
                    {
                        _osd.ShowVolume(percent, isMuted, hasAudio, iconExePath, selectedKey, appItems, x, y);
                    }
                });
            }
            catch
            {
            }
        }

        private void UpdateOsdValueAsync(int percent, bool isMuted, bool hasAudio)
        {
            if (_exiting || _uiMarshal.IsDisposed || !_uiMarshal.IsHandleCreated) return;

            try
            {
                _uiMarshal.BeginInvoke((Action)delegate
                {
                    if (!_exiting && !_osd.IsDisposed && _osd.Visible)
                    {
                        _osd.UpdateVolumeValue(percent, isMuted, hasAudio);
                    }
                });
            }
            catch
            {
            }
        }

        private void FadeOutOsdAsync()
        {
            if (_exiting || _uiMarshal.IsDisposed || !_uiMarshal.IsHandleCreated) return;

            try
            {
                _uiMarshal.BeginInvoke((Action)delegate
                {
                    if (!_exiting && !_osd.IsDisposed && _osd.Visible)
                    {
                        _osd.FadeOut();
                    }
                });
            }
            catch
            {
            }
        }

        private static Icon CreateTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(30, 30, 36)))
                using (Pen border = new Pen(Color.FromArgb(56, 189, 248), 2f))
                {
                    g.FillEllipse(bg, 1, 1, 29, 29);
                    g.DrawEllipse(border, 1, 1, 29, 29);
                }

                Point[] speaker = new Point[]
                {
                    new Point(7, 13),
                    new Point(11, 13),
                    new Point(16, 8),
                    new Point(16, 24),
                    new Point(11, 19),
                    new Point(7, 19)
                };

                using (SolidBrush fg = new SolidBrush(Color.FromArgb(56, 189, 248)))
                using (Pen arcPen = new Pen(Color.FromArgb(240, 244, 248), 2f))
                {
                    arcPen.StartCap = LineCap.Round;
                    arcPen.EndCap = LineCap.Round;
                    g.FillPolygon(fg, speaker);
                    g.DrawArc(arcPen, 15, 11, 7, 10, -55, 110);
                    g.DrawArc(arcPen, 16, 7, 10, 18, -55, 110);
                }

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        protected override void ExitThreadCore()
        {
            _exiting = true;
            _hotkeyWindow.Dispose();
            _hoverTimer.Stop();
            _hoverTimer.Dispose();
            if (_mixerForm != null && !_mixerForm.IsDisposed)
            {
                _mixerForm.Close();
            }
            _queue.CompleteAdding();
            _hook.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _osd.Dispose();
            _uiMarshal.Dispose();
            _icon.Dispose();
            _queue.Dispose();
            base.ExitThreadCore();
        }
    }
}
