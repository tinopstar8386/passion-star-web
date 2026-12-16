using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace PassionRemote
{
    /// <summary>
    /// Compact, sleek corner toast notification (~296x108px).
    /// Cleanly hides after ~2.2 seconds with smooth fade-out (pauses on hover, typing, or pin).
    /// </summary>
    internal class ToastNotificationForm : Form
    {
        private static readonly List<ToastNotificationForm> ActiveToasts = new List<ToastNotificationForm>();

        private readonly ChatRecord _record;
        private readonly Action<string, string, int, string> _quickReplyCallback;
        private readonly Action<string, string, int> _openChatCallback;

        private readonly TextBox _txtReply;
        private readonly RoundButton _btnSend;
        private readonly RoundButton _btnPin;
        private readonly System.Windows.Forms.Timer _holdTimer;
        private readonly System.Windows.Forms.Timer _animTimer;

        private bool _isPinned;
        private bool _isHovered;
        private bool _isFadingOut;
        private int _targetY;

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public ToastNotificationForm(
            ChatRecord record,
            bool stickyByDefault,
            Action<string, string, int, string> quickReplyCallback,
            Action<string, string, int> openChatCallback)
        {
            _record = record;
            _isPinned = stickyByDefault;
            _quickReplyCallback = quickReplyCallback;
            _openChatCallback = openChatCallback;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.BgSurface;
            DoubleBuffered = true;

            bool hasFile = !string.IsNullOrEmpty(record.LocalFilePath);
            int cardW = 298;
            int cardH = hasFile ? 136 : 108;
            Size = new Size(cardW, cardH);

            NativeMethods.ApplyDarkTitleBar(Handle, true, Theme.IsDarkTheme);

            // Compact top header
            var lblSender = new Label
            {
                Text = record.SenderName ?? "Tin nhắn mới",
                Font = Theme.FontBold(9.2f),
                ForeColor = Theme.Accent,
                Location = new Point(12, 8),
                Size = new Size(154, 18),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            var lblTime = new Label
            {
                Text = record.Timestamp.ToString("HH:mm"),
                Font = Theme.FontRegular(7.8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(168, 9),
                Size = new Size(36, 16),
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent
            };

            _btnPin = new RoundButton
            {
                Text = _isPinned ? "Ghim ✓" : "Ghim",
                Font = Theme.FontSemiBold(7.5f),
                NormalColor = _isPinned ? Theme.Accent : Theme.BgElevated,
                HoverColor = Theme.AccentHover,
                ForeColor = _isPinned ? Color.White : Theme.SecondaryBtnText,
                BorderColor = Theme.Border,
                CornerRadius = 5,
                Location = new Point(210, 6),
                Size = new Size(50, 20)
            };
            _btnPin.Click += (s, e) =>
            {
                _isPinned = !_isPinned;
                _btnPin.Text = _isPinned ? "Ghim ✓" : "Ghim";
                _btnPin.NormalColor = _isPinned ? Theme.Accent : Theme.BgElevated;
                _btnPin.ForeColor = _isPinned ? Color.White : Theme.SecondaryBtnText;
                _btnPin.Invalidate();
                if (_isPinned) { _isFadingOut = false; Opacity = 0.98; _holdTimer.Stop(); }
                else { _holdTimer.Interval = 1800; _holdTimer.Start(); }
            };

            var btnClose = new RoundButton
            {
                Text = "✕",
                Font = Theme.FontBold(7.8f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Danger,
                ForeColor = Theme.SecondaryBtnText,
                CornerRadius = 5,
                Location = new Point(265, 6),
                Size = new Size(22, 20)
            };
            btnClose.Click += (s, e) => Close();

            // Message content (crisp, 2 lines max)
            var lblMsg = new Label
            {
                Text = record.Text ?? "",
                Font = Theme.FontRegular(9.3f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(12, 30),
                Size = new Size(cardW - 24, 34),
                BackColor = Color.Transparent,
                AutoEllipsis = true
            };

            int nextY = 68;

            if (hasFile)
            {
                var btnOpenFile = new RoundButton
                {
                    Text = "📂 " + Path.GetFileName(record.LocalFilePath),
                    Font = Theme.FontSemiBold(8f),
                    NormalColor = Theme.BgElevated,
                    HoverColor = Theme.Accent,
                    ForeColor = Theme.SecondaryBtnText,
                    BorderColor = Theme.Accent,
                    CornerRadius = 6,
                    Location = new Point(12, nextY),
                    Size = new Size(cardW - 24, 24)
                };
                btnOpenFile.Click += (s, e) =>
                {
                    try { Process.Start("explorer.exe", "/select,\"" + record.LocalFilePath + "\""); } catch { }
                };
                Controls.Add(btnOpenFile);
                nextY += 29;
            }

            // Slim Inline Quick Reply Bar (NO clutter status line below!)
            _txtReply = new TextBox
            {
                Location = new Point(12, nextY + 1),
                Size = new Size(170, 23),
                Font = Theme.FontRegular(8.8f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            const string placeholder = "Trả lời nhanh...";
            _txtReply.Text = placeholder;
            _txtReply.ForeColor = Theme.TextMuted;
            _txtReply.GotFocus += (s, e) =>
            {
                if (_txtReply.Text == placeholder)
                {
                    _txtReply.Text = "";
                    _txtReply.ForeColor = Theme.TextPrimary;
                }
                _isFadingOut = false;
                Opacity = 0.98;
                _holdTimer.Stop();
            };
            _txtReply.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(_txtReply.Text))
                {
                    _txtReply.Text = placeholder;
                    _txtReply.ForeColor = Theme.TextMuted;
                    if (!_isPinned) { _holdTimer.Interval = 1400; _holdTimer.Start(); }
                }
            };
            _txtReply.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TriggerQuickReply(placeholder); }
                else if (e.KeyCode == Keys.Escape) Close();
            };

            _btnSend = new RoundButton
            {
                Text = "Gửi",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                CornerRadius = 6,
                Location = new Point(187, nextY),
                Size = new Size(46, 24)
            };
            _btnSend.Click += (s, e) => TriggerQuickReply(placeholder);

            var btnOpenChat = new RoundButton
            {
                Text = "Chat",
                Font = Theme.FontSemiBold(8.2f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.BgSelected,
                ForeColor = Theme.SecondaryBtnText,
                BorderColor = Theme.Border,
                CornerRadius = 6,
                Location = new Point(238, nextY),
                Size = new Size(48, 24)
            };
            btnOpenChat.Click += (s, e) =>
            {
                if (_openChatCallback != null)
                    _openChatCallback(_record.SenderName, _record.SenderAddress, _record.SenderPort);
                Close();
            };

            Controls.AddRange(new Control[] { lblSender, lblTime, _btnPin, btnClose, lblMsg, _txtReply, _btnSend, btnOpenChat });

            // Pause fade on hover, resume smooth fade when mouse leaves
            EventHandler onEnter = (s, e) =>
            {
                _isHovered = true;
                _isFadingOut = false;
                Opacity = 0.98;
                _holdTimer.Stop();
            };
            EventHandler onLeave = (s, e) =>
            {
                if (!ClientRectangle.Contains(PointToClient(Cursor.Position)))
                {
                    _isHovered = false;
                    if (!_isPinned && !_txtReply.Focused)
                    {
                        _holdTimer.Interval = 1200;
                        _holdTimer.Start();
                    }
                }
            };
            MouseEnter += onEnter;
            MouseLeave += onLeave;
            foreach (Control c in Controls)
            {
                c.MouseEnter += onEnter;
                c.MouseLeave += onLeave;
            }

            // Stack bottom-right above taskbar
            var wa = Screen.PrimaryScreen.WorkingArea;
            int stackOffset = 0;
            foreach (var t in ActiveToasts)
            {
                if (!t.IsDisposed) stackOffset += t.Height + 8;
            }
            _targetY = wa.Bottom - Height - 12 - stackOffset;
            if (_targetY < wa.Top + 20) _targetY = wa.Bottom - Height - 12;
            Location = new Point(wa.Right - Width - 14, _targetY + 18);
            Opacity = 0.0;

            ActiveToasts.Add(this);

            _animTimer = new System.Windows.Forms.Timer { Interval = 22 };
            _animTimer.Tick += (s, e) =>
            {
                if (_isFadingOut)
                {
                    if (_isPinned || _isHovered || _txtReply.Focused)
                    {
                        _isFadingOut = false;
                        Opacity = 0.98;
                        _animTimer.Stop();
                        return;
                    }
                    double nextOp = Opacity - 0.075;
                    if (nextOp <= 0.04)
                    {
                        _animTimer.Stop();
                        Close();
                    }
                    else
                    {
                        Opacity = nextOp;
                    }
                }
                else
                {
                    if (Opacity < 0.97) Opacity = Math.Min(0.97, Opacity + 0.16);
                    if (Top > _targetY) Top = Math.Max(_targetY, Top - 3);
                    if (Opacity >= 0.97 && Top <= _targetY) _animTimer.Stop();
                }
            };

            // Hold ~2.2 seconds then trigger smooth fade-out!
            _holdTimer = new System.Windows.Forms.Timer { Interval = 2200 };
            _holdTimer.Tick += (s, e) =>
            {
                _holdTimer.Stop();
                if (_isPinned || _isHovered || _txtReply.Focused) return;
                _isFadingOut = true;
                _animTimer.Start();
            };

            Shown += (s, e) =>
            {
                _animTimer.Start();
                if (!_isPinned) _holdTimer.Start();
            };

            FormClosed += (s, e) =>
            {
                _animTimer.Dispose();
                _holdTimer.Dispose();
                ActiveToasts.Remove(this);
                RepositionToasts();
            };
        }

        private void TriggerQuickReply(string placeholder)
        {
            string reply = _txtReply.Text.Trim();
            if (string.IsNullOrEmpty(reply) || reply == placeholder) return;

            _btnSend.Enabled = false;
            _btnSend.Text = "✓";
            _btnSend.NormalColor = Theme.Success;
            _btnSend.Invalidate();

            if (_quickReplyCallback != null)
                _quickReplyCallback(_record.SenderName, _record.SenderAddress, _record.SenderPort, reply);

            _txtReply.Text = "";
            _isFadingOut = true;
            _animTimer.Start();
        }

        private static void RepositionToasts()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            int offset = 0;
            foreach (var t in ActiveToasts)
            {
                if (t.IsDisposed) continue;
                int y = wa.Bottom - t.Height - 12 - offset;
                if (y < wa.Top + 20) y = wa.Bottom - t.Height - 12;
                t.Top = y;
                offset += t.Height + 8;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Border, 1.2f))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            using (var br = new SolidBrush(Theme.Accent))
                e.Graphics.FillRectangle(br, 0, 0, 4, Height);
        }
    }
}
