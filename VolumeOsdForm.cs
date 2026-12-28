using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarVolumeScroll
{
    public class VolumeOsdForm : Form
    {
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;

        private const int ULW_ALPHA = 0x00000002;
        private const byte AC_SRC_OVER = 0x00;
        private const byte AC_SRC_ALPHA = 0x01;

        private const int SW_SHOWNOACTIVATE = 4;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        private const int SliderWidth = 46;
        private const int DefaultHeight = 176;
        private const int MinHeight = 136;
        private const int MaxHeight = 200;
        private const int TrackWidth = 6;
        private const int TrackTop = 26;
        private const int TrackBottomPadding = 38;
        private const int HitStripWidth = 34;
        private const int IconSize = 26;

        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref POINT pptDst,
            ref SIZE psize,
            IntPtr hdcSrc,
            ref POINT pptSrc,
            int crKey,
            ref BLENDFUNCTION pblend,
            int dwFlags);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", ExactSpelling = true)]
        private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private int _percent = 0;
        private double _displayPercent = 0.0;
        private bool _isMuted = false;
        private bool _hasAudio = true;
        private bool _isDragging = false;
        private bool _isMouseOver = false;

        private string _cachedIconPath = string.Empty;
        private Bitmap _cachedIcon = null;

        private double _currentAlpha = 0.0;
        private double _targetAlpha = 0.0;
        private DateTime _lastAnimTick = DateTime.UtcNow;
        private readonly Timer _animTimer;

        private Rectangle _currentPosRect = Rectangle.Empty;
        private bool _needsRender = true;
        private int _lastRenderedByteAlpha = -1;
        private double _lastRenderedDisplayPct = -1.0;

        private readonly Font _labelFont;

        public Action<int> OnSliderVolumeChanged;
        public Action OnMuteToggled;

        public bool LastPresentSucceeded { get; private set; }
        public int LastPresentError { get; private set; }

        public bool IsMouseOverOrDragging
        {
            get { return _isMouseOver || _isDragging; }
        }

        public bool IsFadingOut
        {
            get { return _targetAlpha <= 0.0 && Visible; }
        }

        public VolumeOsdForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Size = new Size(SliderWidth, DefaultHeight);

            _labelFont = new Font("Segoe UI", 8.0f, FontStyle.Bold);

            _animTimer = new Timer();
            _animTimer.Interval = 16;
            _animTimer.Tick += OnAnimTick;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        public void ShowVolume(int percent, bool isMuted, bool hasAudio, string iconExePath, Rectangle thumbRect, Rectangle buttonRect, int cursorX, int cursorY, bool hasPreviewWindow)
        {
            if (!_isDragging)
            {
                int clamped = Math.Max(0, Math.Min(100, percent));
                if (clamped != _percent)
                {
                    if (!Visible)
                    {
                        _displayPercent = clamped;
                    }
                    _percent = clamped;
                    _needsRender = true;
                }
                else if (!Visible)
                {
                    _displayPercent = clamped;
                }
            }

            if (isMuted != _isMuted || hasAudio != _hasAudio)
            {
                _isMuted = isMuted;
                _hasAudio = hasAudio;
                _needsRender = true;
            }

            if (UpdateIcon(iconExePath))
            {
                _needsRender = true;
            }

            UpdatePosition(thumbRect, buttonRect, cursorX, cursorY, hasPreviewWindow);

            _targetAlpha = 1.0;
            if (!Visible)
            {
                _currentAlpha = 0.0;
                _lastRenderedByteAlpha = -1;
                _needsRender = true;
                ShowWindow(Handle, SW_SHOWNOACTIVATE);
                Visible = true;
            }

            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

            _lastAnimTick = DateTime.UtcNow;
            if (!_animTimer.Enabled)
            {
                _animTimer.Start();
            }

            RenderLayered();
        }

        public void RepositionOnly(Rectangle thumbRect, Rectangle buttonRect, int cursorX, int cursorY)
        {
            if (!Visible && _targetAlpha <= 0.0)
            {
                return;
            }
            if (UpdatePosition(thumbRect, buttonRect, cursorX, cursorY, true))
            {
                _needsRender = true;
                RenderLayered();
            }
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        public void UpdateVolumeValue(int percent, bool isMuted, bool hasAudio)
        {
            bool changed = false;
            if (!_isDragging)
            {
                int clamped = Math.Max(0, Math.Min(100, percent));
                if (clamped != _percent)
                {
                    _percent = clamped;
                    changed = true;
                }
            }
            if (isMuted != _isMuted || hasAudio != _hasAudio)
            {
                _isMuted = isMuted;
                _hasAudio = hasAudio;
                changed = true;
            }
            if (changed)
            {
                _needsRender = true;
                if (Visible)
                {
                    _lastAnimTick = DateTime.UtcNow;
                    if (!_animTimer.Enabled)
                    {
                        _animTimer.Start();
                    }
                    RenderLayered();
                }
            }
        }

        public void FadeOut()
        {
            if (!Visible && _targetAlpha <= 0.0)
            {
                return;
            }
            _isDragging = false;
            _isMouseOver = false;
            _targetAlpha = 0.0;
            _lastAnimTick = DateTime.UtcNow;
            if (!_animTimer.Enabled)
            {
                _animTimer.Start();
            }
        }

        private bool UpdateIcon(string iconExePath)
        {
            string normalized = iconExePath ?? string.Empty;
            if (string.Equals(_cachedIconPath, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            _cachedIconPath = normalized;
            if (_cachedIcon != null)
            {
                _cachedIcon.Dispose();
                _cachedIcon = null;
            }

            if (!string.IsNullOrEmpty(normalized) && File.Exists(normalized))
            {
                try
                {
                    SHFILEINFO shfi;
                    IntPtr res = SHGetFileInfo(normalized, 0, out shfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_ICON | SHGFI_LARGEICON);
                    if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                    {
                        try
                        {
                            using (Icon ico = Icon.FromHandle(shfi.hIcon))
                            {
                                _cachedIcon = ico.ToBitmap();
                            }
                        }
                        finally
                        {
                            DestroyIcon(shfi.hIcon);
                        }
                    }
                }
                catch
                {
                }

                if (_cachedIcon == null)
                {
                    try
                    {
                        using (Icon ico = Icon.ExtractAssociatedIcon(normalized))
                        {
                            if (ico != null)
                            {
                                _cachedIcon = ico.ToBitmap();
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }

            return true;
        }

        private bool UpdatePosition(Rectangle thumbRect, Rectangle buttonRect, int cursorX, int cursorY, bool hasPreviewWindow)
        {
            // Fixed, unobtrusive spot on the active monitor: bottom-right corner, cleanly above taskbar/dock
            Screen screen = Screen.FromPoint(new Point(cursorX, cursorY));
            Rectangle bounds = screen.Bounds;

            int x = bounds.Right - SliderWidth - 18;
            int y = bounds.Bottom - DefaultHeight - 86;

            Rectangle nextRect = new Rectangle(x, y, SliderWidth, DefaultHeight);
            if (nextRect != _currentPosRect)
            {
                _currentPosRect = nextRect;
                Size = new Size(nextRect.Width, nextRect.Height);
                Location = new Point(nextRect.X, nextRect.Y);
                return true;
            }
            return false;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            double dt = (now - _lastAnimTick).TotalSeconds;
            _lastAnimTick = now;
            if (dt <= 0.0) dt = 0.016;
            if (dt > 0.08) dt = 0.08;

            // Smooth ~110ms fade-in / ~130ms fade-out
            double speed = _targetAlpha > _currentAlpha ? (1.0 / 0.11) : (1.0 / 0.13);
            if (_currentAlpha < _targetAlpha)
            {
                _currentAlpha += dt * speed;
                if (_currentAlpha >= _targetAlpha)
                {
                    _currentAlpha = _targetAlpha;
                }
            }
            else if (_currentAlpha > _targetAlpha)
            {
                _currentAlpha -= dt * speed;
                if (_currentAlpha <= _targetAlpha)
                {
                    _currentAlpha = _targetAlpha;
                }
            }

            // Smooth exponential interpolation of slider level (instant when dragging)
            if (_isDragging)
            {
                _displayPercent = _percent;
            }
            else
            {
                double diff = _percent - _displayPercent;
                if (Math.Abs(diff) < 0.25)
                {
                    _displayPercent = _percent;
                }
                else
                {
                    double factor = 1.0 - Math.Exp(-24.0 * dt);
                    _displayPercent += diff * factor;
                    _needsRender = true;
                }
            }

            if (_targetAlpha <= 0.0 && _currentAlpha <= 0.01)
            {
                _currentAlpha = 0.0;
                _animTimer.Stop();
                if (Visible)
                {
                    Hide();
                }
                return;
            }

            bool pctSettled = Math.Abs(_percent - _displayPercent) < 0.25;
            if (_currentAlpha == _targetAlpha && pctSettled && !_needsRender)
            {
                _animTimer.Stop();
                return;
            }

            RenderLayered();
        }

        private void RenderLayered()
        {
            if (!IsHandleCreated || _currentPosRect.IsEmpty)
            {
                return;
            }

            int byteAlpha = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, _currentAlpha)) * 255.0);
            if (!_needsRender && byteAlpha == _lastRenderedByteAlpha && Math.Abs(_displayPercent - _lastRenderedDisplayPct) < 0.1)
            {
                return;
            }

            _needsRender = false;
            _lastRenderedByteAlpha = byteAlpha;
            _lastRenderedDisplayPct = _displayPercent;

            int w = _currentPosRect.Width;
            int h = _currentPosRect.Height;
            if (w <= 0 || h <= 0)
            {
                return;
            }

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                    // Invisible alpha=1 hit strip so thin slider is effortless to grab & drag
                    int hitX = (w - HitStripWidth) / 2;
                    using (SolidBrush hitBrush = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
                    {
                        g.FillRectangle(hitBrush, hitX, 0, HitStripWidth, h);
                    }

                    // Top compact percentage label
                    string labelText;
                    Color labelColor;
                    if (!_hasAudio)
                    {
                        labelText = "—";
                        labelColor = Color.FromArgb(190, 200, 212);
                    }
                    else if (_isMuted)
                    {
                        labelText = "M";
                        labelColor = Color.FromArgb(245, 158, 11);
                    }
                    else
                    {
                        labelText = _percent + "%";
                        labelColor = Color.FromArgb(248, 250, 252);
                    }

                    RectangleF textRect = new RectangleF(0, 2, w, 19);
                    RectangleF shadowRect = new RectangleF(0, 3, w, 19);
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;

                    using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
                    using (SolidBrush textBrush = new SolidBrush(labelColor))
                    {
                        g.DrawString(labelText, _labelFont, shadowBrush, shadowRect, sf);
                        g.DrawString(labelText, _labelFont, textBrush, textRect, sf);
                    }
                    sf.Dispose();

                    // Vertical track geometry
                    int trackX = (w - TrackWidth) / 2;
                    int trackBottom = h - TrackBottomPadding;
                    int trackH = trackBottom - TrackTop;
                    if (trackH < 40) trackH = 40;

                    Rectangle trackRect = new Rectangle(trackX, TrackTop, TrackWidth, trackH);
                    using (GraphicsPath trackPath = CreateRoundedRect(trackRect, 3))
                    using (SolidBrush grooveBrush = new SolidBrush(Color.FromArgb(165, 16, 18, 24)))
                    using (Pen rimPen = new Pen(Color.FromArgb(80, 255, 255, 255), 1f))
                    {
                        g.FillPath(grooveBrush, trackPath);
                        g.DrawPath(rimPen, trackPath);
                    }

                    Color accentTop = _isMuted ? Color.FromArgb(251, 191, 36) : Color.FromArgb(56, 189, 248);
                    Color accentBottom = _isMuted ? Color.FromArgb(217, 119, 6) : Color.FromArgb(2, 132, 199);

                    double pctRatio = Math.Max(0.0, Math.Min(1.0, _displayPercent / 100.0));

                    // Filled vertical bar with smooth gradient (bottom = 0%, top = 100%)
                    if (_hasAudio && pctRatio > 0.005)
                    {
                        int fillH = (int)Math.Round(trackH * pctRatio);
                        if (fillH < 6) fillH = 6;
                        if (fillH > trackH) fillH = trackH;

                        Rectangle fillRect = new Rectangle(trackX, trackBottom - fillH, TrackWidth, fillH);
                        using (GraphicsPath fillPath = CreateRoundedRect(fillRect, 3))
                        using (LinearGradientBrush fillBrush = new LinearGradientBrush(
                            new Rectangle(trackX, TrackTop, TrackWidth, trackH),
                            accentTop,
                            accentBottom,
                            LinearGradientMode.Vertical))
                        {
                            g.FillPath(fillBrush, fillPath);
                        }
                    }

                    // Glowing white circular draggable thumb
                    if (_hasAudio)
                    {
                        int thumbRadius = _isDragging ? 7 : 6;
                        int thumbCx = w / 2;
                        int thumbCy = trackBottom - (int)Math.Round(trackH * pctRatio);
                        if (thumbCy < TrackTop + 2) thumbCy = TrackTop + 2;
                        if (thumbCy > trackBottom - 2) thumbCy = trackBottom - 2;

                        Rectangle glowRect = new Rectangle(thumbCx - thumbRadius - 2, thumbCy - thumbRadius - 2, (thumbRadius + 2) * 2, (thumbRadius + 2) * 2);
                        Rectangle thumbRect = new Rectangle(thumbCx - thumbRadius, thumbCy - thumbRadius, thumbRadius * 2, thumbRadius * 2);

                        using (SolidBrush glow = new SolidBrush(Color.FromArgb(75, accentTop.R, accentTop.G, accentTop.B)))
                        using (SolidBrush thumbBrush = new SolidBrush(Color.White))
                        using (Pen thumbPen = new Pen(accentTop, 1.8f))
                        {
                            g.FillEllipse(glow, glowRect);
                            g.FillEllipse(thumbBrush, thumbRect);
                            g.DrawEllipse(thumbPen, thumbRect);
                        }
                    }

                    // Bottom app icon / mute button
                    int iconX = (w - IconSize) / 2;
                    int iconY = h - IconSize - 6;
                    Rectangle iconRect = new Rectangle(iconX, iconY, IconSize, IconSize);
                    if (_cachedIcon != null)
                    {
                        Rectangle haloRect = new Rectangle(iconX - 3, iconY - 3, IconSize + 6, IconSize + 6);
                        using (SolidBrush haloBrush = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
                        {
                            g.FillEllipse(haloBrush, haloRect);
                        }
                        g.DrawImage(_cachedIcon, iconRect);
                        if (_isMuted)
                        {
                            Rectangle badge = new Rectangle(iconRect.Right - 10, iconRect.Bottom - 10, 11, 11);
                            using (SolidBrush b = new SolidBrush(Color.FromArgb(245, 158, 11)))
                            using (Pen p = new Pen(Color.FromArgb(20, 20, 26), 1.4f))
                            {
                                g.FillEllipse(b, badge);
                                g.DrawLine(p, badge.X + 3, badge.Y + 3, badge.Right - 3, badge.Bottom - 3);
                                g.DrawLine(p, badge.Right - 3, badge.Y + 3, badge.X + 3, badge.Bottom - 3);
                            }
                        }
                    }
                    else
                    {
                        DrawMiniSpeaker(g, iconRect, _isMuted || !_hasAudio);
                    }
                }

                PresentBitmap(bmp, _currentPosRect.X, _currentPosRect.Y, (byte)byteAlpha);
            }
        }

        private static void DrawMiniSpeaker(Graphics g, Rectangle rect, bool muted)
        {
            Color c = muted ? Color.FromArgb(245, 158, 11) : Color.FromArgb(226, 232, 240);
            int cx = rect.X;
            int cy = rect.Y;
            Point[] body = new Point[]
            {
                new Point(cx + 3, cy + 7),
                new Point(cx + 7, cy + 7),
                new Point(cx + 11, cy + 3),
                new Point(cx + 11, cy + 17),
                new Point(cx + 7, cy + 13),
                new Point(cx + 3, cy + 13)
            };
            using (SolidBrush b = new SolidBrush(c))
            using (Pen p = new Pen(c, 1.6f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.FillPolygon(b, body);
                if (muted)
                {
                    g.DrawLine(p, cx + 14, cy + 7, cx + 19, cy + 13);
                    g.DrawLine(p, cx + 19, cy + 7, cx + 14, cy + 13);
                }
                else
                {
                    g.DrawArc(p, cx + 10, cy + 6, 6, 8, -55, 110);
                    g.DrawArc(p, cx + 12, cy + 4, 7, 12, -55, 110);
                }
            }
        }

        private void PresentBitmap(Bitmap bmp, int x, int y, byte alpha)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = IntPtr.Zero;
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                memDc = CreateCompatibleDC(screenDc);
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                SIZE size;
                size.cx = bmp.Width;
                size.cy = bmp.Height;

                POINT pointSource;
                pointSource.x = 0;
                pointSource.y = 0;

                POINT topPos;
                topPos.x = x;
                topPos.y = y;

                BLENDFUNCTION blend;
                blend.BlendOp = AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = alpha;
                blend.AlphaFormat = AC_SRC_ALPHA;

                bool ok = UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memDc, ref pointSource, 0, ref blend, ULW_ALPHA);
                LastPresentSucceeded = ok;
                LastPresentError = ok ? 0 : Marshal.GetLastWin32Error();
            }
            finally
            {
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    SelectObject(memDc, oldBitmap);
                    DeleteObject(hBitmap);
                }
                if (memDc != IntPtr.Zero) DeleteDC(memDc);
            }
        }

        private int PercentFromMouseY(int mouseY)
        {
            int trackBottom = _currentPosRect.Height - TrackBottomPadding;
            int trackH = trackBottom - TrackTop;
            if (trackH <= 0) return 0;

            double ratio = (double)(trackBottom - mouseY) / (double)trackH;
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > 1.0) ratio = 1.0;
            return (int)Math.Round(ratio * 100.0);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _isMouseOver = true;
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _isMouseOver = false;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!_hasAudio)
            {
                base.OnMouseDown(e);
                return;
            }

            int iconTop = _currentPosRect.Height - IconSize - 10;
            if (e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && (e.Y <= 22 || e.Y >= iconTop)))
            {
                if (OnMuteToggled != null)
                {
                    OnMuteToggled();
                }
                base.OnMouseDown(e);
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                _isDragging = true;
                Capture = true;
                int pct = PercentFromMouseY(e.Y);
                _percent = pct;
                _displayPercent = pct;
                _needsRender = true;
                RenderLayered();
                if (OnSliderVolumeChanged != null)
                {
                    OnSliderVolumeChanged(pct);
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _isMouseOver = true;
            if (_isDragging && _hasAudio)
            {
                int pct = PercentFromMouseY(e.Y);
                if (pct != _percent)
                {
                    _percent = pct;
                    _displayPercent = pct;
                    _needsRender = true;
                    RenderLayered();
                    if (OnSliderVolumeChanged != null)
                    {
                        OnSliderVolumeChanged(pct);
                    }
                }
            }
            else if (_hasAudio)
            {
                Cursor = Cursors.Hand;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_isDragging)
            {
                _isDragging = false;
                Capture = false;
                _needsRender = true;
                RenderLayered();
            }
            base.OnMouseUp(e);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animTimer.Stop();
                _animTimer.Dispose();
                _labelFont.Dispose();
                if (_cachedIcon != null)
                {
                    _cachedIcon.Dispose();
                    _cachedIcon = null;
                }
            }
            base.Dispose(disposing);
        }
    }
}
