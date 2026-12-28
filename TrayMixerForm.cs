using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace TaskbarVolumeScroll
{
    public class TrayMixerForm : Form
    {
        private const int FormWidth = 340;
        private const int RowHeight = 52;
        private const int HeaderHeight = 38;
        private const int BottomPad = 10;

        private readonly AudioManager _audio;
        private readonly List<MixerRow> _rows = new List<MixerRow>();
        private readonly Font _headerFont;
        private readonly Font _titleFont;
        private readonly Font _pctFont;
        private readonly List<Bitmap> _bitmaps = new List<Bitmap>();

        private MixerRow _dragRow = null;

        private class MixerRow
        {
            public bool IsMaster;
            public string Title;
            public uint ProcessId;
            public string ExePath;
            public string ProcessName;
            public int Percent;
            public bool IsMuted;
            public Bitmap IconBmp;
            public Rectangle RowRect;
            public Rectangle IconRect;
            public Rectangle TrackRect;
            public Rectangle HitRect;
        }

        public TrayMixerForm(AudioManager audio)
        {
            _audio = audio;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(26, 27, 34);
            Opacity = 0.97;
            KeyPreview = true;

            _headerFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _titleFont = new Font("Segoe UI", 9.0f, FontStyle.Regular);
            _pctFont = new Font("Segoe UI", 9.0f, FontStyle.Bold);

            Deactivate += delegate
            {
                Close();
            };

            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    Close();
                }
            };

            BuildRows();
            ApplyLayoutAndPosition();
        }

        private void BuildRows()
        {
            float masterVol;
            bool masterMuted;
            _audio.GetMasterVolume(out masterVol, out masterMuted);

            MixerRow master = new MixerRow();
            master.IsMaster = true;
            master.Title = "Системная громкость";
            master.Percent = (int)Math.Round(masterVol * 100.0);
            master.IsMuted = masterMuted;
            _rows.Add(master);

            List<AudioSessionInfo> sessions = _audio.ListSessions();
            for (int i = 0; i < sessions.Count; i++)
            {
                AudioSessionInfo s = sessions[i];
                if (string.Equals(s.ProcessName, "Glass Dock", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                MixerRow r = new MixerRow();
                r.IsMaster = false;
                r.ProcessId = s.ProcessId;
                r.ExePath = s.ExecutablePath;
                r.ProcessName = s.ProcessName;
                r.Title = !string.IsNullOrEmpty(s.FileDescription) ? s.FileDescription : s.ProcessName;
                r.Percent = (int)Math.Round(s.Volume * 100.0);
                r.IsMuted = s.IsMuted;

                if (!string.IsNullOrEmpty(s.ExecutablePath) && File.Exists(s.ExecutablePath))
                {
                    try
                    {
                        using (Icon ico = Icon.ExtractAssociatedIcon(s.ExecutablePath))
                        {
                            if (ico != null)
                            {
                                r.IconBmp = ico.ToBitmap();
                                _bitmaps.Add(r.IconBmp);
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                _rows.Add(r);
            }
        }

        private void ApplyLayoutAndPosition()
        {
            int totalH = HeaderHeight + _rows.Count * RowHeight + BottomPad;
            if (totalH > 460) totalH = 460;
            Size = new Size(FormWidth, totalH);

            int y = HeaderHeight;
            for (int i = 0; i < _rows.Count; i++)
            {
                MixerRow r = _rows[i];
                r.RowRect = new Rectangle(0, y, FormWidth, RowHeight);
                r.IconRect = new Rectangle(14, y + 14, 24, 24);
                r.TrackRect = new Rectangle(50, y + 32, FormWidth - 68, 6);
                r.HitRect = new Rectangle(46, y + 22, FormWidth - 60, 26);
                y += RowHeight;
            }

            using (GraphicsPath path = CreateRoundedRect(new Rectangle(0, 0, Width, Height), 12))
            {
                Region = new Region(path);
            }

            Point cur = Cursor.Position;
            Screen screen = Screen.FromPoint(cur);
            Rectangle work = screen.WorkingArea;
            int margin = 12;

            int x = cur.X - Width / 2;
            int top = work.Bottom - Height - margin;
            if (x < work.Left + margin) x = work.Left + margin;
            if (x + Width > work.Right - margin) x = work.Right - Width - margin;
            if (top < work.Top + margin) top = work.Top + margin;

            Location = new Point(x, top);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            using (Pen border = new Pen(Color.FromArgb(65, 255, 255, 255), 1f))
            using (GraphicsPath path = CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 12))
            {
                g.DrawPath(border, path);
            }

            Rectangle headerRect = new Rectangle(14, 8, Width - 28, 24);
            TextRenderer.DrawText(g, "Микшер громкости", _headerFont, headerRect, Color.FromArgb(240, 244, 248),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            using (Pen div = new Pen(Color.FromArgb(35, 255, 255, 255), 1f))
            {
                g.DrawLine(div, 14, HeaderHeight - 1, Width - 14, HeaderHeight - 1);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                MixerRow r = _rows[i];

                if (r.IconBmp != null)
                {
                    g.DrawImage(r.IconBmp, r.IconRect);
                }
                else
                {
                    DrawSpeaker(g, r.IconRect, r.IsMuted);
                }

                Rectangle titleRect = new Rectangle(50, r.RowRect.Y + 8, FormWidth - 116, 20);
                TextRenderer.DrawText(g, r.Title, _titleFont, titleRect, Color.FromArgb(228, 234, 242),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                string pctText = r.IsMuted ? "MUTE" : (r.Percent + "%");
                Color pctColor = r.IsMuted ? Color.FromArgb(245, 158, 11) : Color.FromArgb(56, 189, 248);
                Rectangle pctRect = new Rectangle(FormWidth - 68, r.RowRect.Y + 8, 52, 20);
                TextRenderer.DrawText(g, pctText, _pctFont, pctRect, pctColor,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                using (GraphicsPath tp = CreateRoundedRect(r.TrackRect, 3))
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(62, 66, 78)))
                {
                    g.FillPath(tb, tp);
                }

                Color accent = r.IsMuted ? Color.FromArgb(245, 158, 11) : Color.FromArgb(56, 189, 248);
                int fillW = (int)Math.Round(r.TrackRect.Width * (r.Percent / 100.0));
                if (fillW > 0)
                {
                    if (fillW < 6) fillW = 6;
                    Rectangle fr = new Rectangle(r.TrackRect.X, r.TrackRect.Y, fillW, r.TrackRect.Height);
                    using (GraphicsPath fp = CreateRoundedRect(fr, 3))
                    using (SolidBrush fb = new SolidBrush(accent))
                    {
                        g.FillPath(fb, fp);
                    }
                }

                int thumbCx = r.TrackRect.X + (int)Math.Round(r.TrackRect.Width * (r.Percent / 100.0));
                int thumbCy = r.TrackRect.Y + r.TrackRect.Height / 2;
                Rectangle thumb = new Rectangle(thumbCx - 6, thumbCy - 6, 12, 12);
                using (SolidBrush wb = new SolidBrush(Color.White))
                using (Pen ap = new Pen(accent, 1.8f))
                {
                    g.FillEllipse(wb, thumb);
                    g.DrawEllipse(ap, thumb);
                }
            }
        }

        private static void DrawSpeaker(Graphics g, Rectangle rect, bool muted)
        {
            Color c = muted ? Color.FromArgb(245, 158, 11) : Color.FromArgb(56, 189, 248);
            int cx = rect.X;
            int cy = rect.Y;
            Point[] body = new Point[]
            {
                new Point(cx + 3, cy + 9),
                new Point(cx + 7, cy + 9),
                new Point(cx + 12, cy + 4),
                new Point(cx + 12, cy + 20),
                new Point(cx + 7, cy + 15),
                new Point(cx + 3, cy + 15)
            };
            using (SolidBrush b = new SolidBrush(c))
            using (Pen p = new Pen(c, 1.8f))
            {
                g.FillPolygon(b, body);
                if (muted)
                {
                    g.DrawLine(p, cx + 15, cy + 9, cx + 21, cy + 15);
                    g.DrawLine(p, cx + 21, cy + 9, cx + 15, cy + 15);
                }
                else
                {
                    g.DrawArc(p, cx + 11, cy + 7, 7, 10, -55, 110);
                    g.DrawArc(p, cx + 13, cy + 4, 9, 16, -55, 110);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    MixerRow r = _rows[i];
                    if (r.IconRect.Contains(e.Location))
                    {
                        ToggleRowMute(r);
                        return;
                    }
                    if (r.HitRect.Contains(e.Location))
                    {
                        _dragRow = r;
                        Capture = true;
                        ApplyRowVolume(r, e.X);
                        return;
                    }
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragRow != null)
            {
                ApplyRowVolume(_dragRow, e.X);
            }
            else
            {
                bool over = false;
                for (int i = 0; i < _rows.Count; i++)
                {
                    if (_rows[i].HitRect.Contains(e.Location) || _rows[i].IconRect.Contains(e.Location))
                    {
                        over = true;
                        break;
                    }
                }
                Cursor = over ? Cursors.Hand : Cursors.Default;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragRow != null)
            {
                _dragRow = null;
                Capture = false;
            }
            base.OnMouseUp(e);
        }

        private void ApplyRowVolume(MixerRow r, int mouseX)
        {
            double ratio = (double)(mouseX - r.TrackRect.X) / (double)r.TrackRect.Width;
            if (ratio < 0.0) ratio = 0.0;
            if (ratio > 1.0) ratio = 1.0;
            int pct = (int)Math.Round(ratio * 100.0);
            r.Percent = pct;

            bool muted;
            if (r.IsMaster)
            {
                if (_audio.SetMasterVolume(pct, out muted))
                {
                    r.IsMuted = muted;
                }
            }
            else
            {
                HashSet<uint> pids = new HashSet<uint>();
                if (r.ProcessId != 0) pids.Add(r.ProcessId);
                HashSet<string> exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(r.ExePath)) exes.Add(r.ExePath);
                HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(r.ProcessName)) names.Add(r.ProcessName);
                if (_audio.SetSessionsVolume(pids, exes, names, pct, out muted))
                {
                    r.IsMuted = muted;
                }
            }

            Invalidate(r.RowRect);
        }

        private void ToggleRowMute(MixerRow r)
        {
            float vol;
            bool muted;
            if (r.IsMaster)
            {
                if (_audio.ToggleMasterMute(out vol, out muted))
                {
                    r.Percent = (int)Math.Round(vol * 100.0);
                    r.IsMuted = muted;
                }
            }
            else
            {
                HashSet<uint> pids = new HashSet<uint>();
                if (r.ProcessId != 0) pids.Add(r.ProcessId);
                HashSet<string> exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(r.ExePath)) exes.Add(r.ExePath);
                HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(r.ProcessName)) names.Add(r.ProcessName);
                if (_audio.ToggleSessionsMute(pids, exes, names, out vol, out muted))
                {
                    r.Percent = (int)Math.Round(vol * 100.0);
                    r.IsMuted = muted;
                }
            }

            Invalidate(r.RowRect);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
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
                _headerFont.Dispose();
                _titleFont.Dispose();
                _pctFont.Dispose();
                for (int i = 0; i < _bitmaps.Count; i++)
                {
                    _bitmaps[i].Dispose();
                }
                _bitmaps.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
