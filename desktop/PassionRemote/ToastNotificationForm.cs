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
    /// Floating bottom-right notification toast with inline Quick Reply,
    /// Pin-as-Sticky-Note, Open File, and Open Chat actions.
    /// Does not steal focus when appearing.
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
        private readonly Label _lblStatus;
        private readonly System.Windows.Forms.Timer _autoCloseTimer;
        private readonly System.Windows.Forms.Timer _animTimer;

        private bool _isPinned;
        private bool _isHovered;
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
            int cardHeight = hasFile ? 204 : 176;
            Size = new Size(372, cardHeight);

            NativeMethods.ApplyDarkTitleBar(Handle, true);

            // Top header row
            var lblSender = new Label
            {
                Text = "💬  " + (record.SenderName ?? "Máy khác"),
                Font = Theme.FontBold(10f),
                ForeColor = Theme.AccentHover,
                Location = new Point(16, 12),
                Size = new Size(210, 22),
                BackColor = Color.Transparent
            };

            var lblTime = new Label
            {
                Text = record.Timestamp.ToString("HH:mm"),
                Font = Theme.FontRegular(8.5f),
                ForeColor = Theme.TextMuted,
                Location = new Point(228, 14),
                Size = new Size(44, 18),
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent
            };

            _btnPin = new RoundButton
            {
                Text = _isPinned ? "Đã ghim" : "Ghim",
                Font = Theme.FontSemiBold(8f),
                NormalColor = _isPinned ? Theme.Indigo : Theme.BgElevated,
                HoverColor = Theme.IndigoHover,
                BorderColor = Theme.Border,
                CornerRadius = 6,
                Location = new Point(276, 10),
                Size = new Size(56, 24)
            };
            _btnPin.Click += (s, e) =>
            {
                _isPinned = !_isPinned;
                _btnPin.Text = _isPinned ? "Đã ghim" : "Ghim";
                _btnPin.NormalColor = _isPinned ? Theme.Indigo : Theme.BgElevated;
                _btnPin.Invalidate();
            };

            var btnClose = new RoundButton
            {
                Text = "✕",
                Font = Theme.FontBold(8.5f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Danger,
                CornerRadius = 6,
                Location = new Point(336, 10),
                Size = new Size(24, 24)
            };
            btnClose.Click += (s, e) => Close();

            // Message content
            var lblMsg = new Label
            {
                Text = record.Text ?? "",
                Font = Theme.FontRegular(10f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(16, 40),
                Size = new Size(340, 48),
                BackColor = Color.Transparent,
                AutoEllipsis = true
            };

            int nextY = 92;

            if (hasFile)
            {
                var btnOpenFile = new RoundButton
                {
                    Text = "📂  Mở tệp: " + Path.GetFileName(record.LocalFilePath),
                    Font = Theme.FontSemiBold(8.5f),
                    NormalColor = Color.FromArgb(30, 58, 95),
                    HoverColor = Theme.Accent,
                    BorderColor = Theme.Accent,
                    CornerRadius = 6,
                    Location = new Point(16, nextY),
                    Size = new Size(340, 26)
                };
                btnOpenFile.Click += (s, e) =>
                {
                    try
                    {
                        Process.Start("explorer.exe", "/select,\"" + record.LocalFilePath + "\"");
                    }
                    catch { }
                };
                Controls.Add(btnOpenFile);
                nextY += 32;
            }

            // Quick Reply Box
            _txtReply = new TextBox
            {
                Location = new Point(16, nextY),
                Size = new Size(216, 26),
                Font = Theme.FontRegular(9.5f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle
            };
            // Placeholder behavior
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
                _autoCloseTimer.Stop();
            };
            _txtReply.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(_txtReply.Text))
                {
                    _txtReply.Text = placeholder;
                    _txtReply.ForeColor = Theme.TextMuted;
                }
            };
            _txtReply.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    TriggerQuickReply(placeholder);
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    Close();
                }
            };

            _btnSend = new RoundButton
            {
                Text = "Gửi",
                Font = Theme.FontSemiBold(8.8f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                CornerRadius = 6,
                Location = new Point(238, nextY - 1),
                Size = new Size(52, 26)
            };
            _btnSend.Click += (s, e) => TriggerQuickReply(placeholder);

            var btnOpenChat = new RoundButton
            {
                Text = "Chat",
                Font = Theme.FontSemiBold(8.5f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                CornerRadius = 6,
                Location = new Point(295, nextY - 1),
                Size = new Size(61, 26)
            };
            btnOpenChat.Click += (s, e) =>
            {
                if (_openChatCallback != null)
                    _openChatCallback(_record.SenderName, _record.SenderAddress, _record.SenderPort);
                Close();
            };

            _lblStatus = new Label
            {
                Text = "Từ " + (_record.SenderAddress ?? "LAN") + " • Bấm vào ô trên để trả lời ngay",
                Font = Theme.FontRegular(8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(16, nextY + 32),
                Size = new Size(340, 18),
                BackColor = Color.Transparent
            };

            Controls.AddRange(new Control[] { lblSender, lblTime, _btnPin, btnClose, lblMsg, _txtReply, _btnSend, btnOpenChat, _lblStatus });

            // Hover detection on form & children to pause auto-dismiss
            Action hookHover = () =>
            {
                MouseEnter += (s, e) => _isHovered = true;
                MouseLeave += (s, e) => _isHovered = false;
                foreach (Control c in Controls)
                {
                    c.MouseEnter += (s, e) => _isHovered = true;
                    c.MouseLeave += (s, e) => _isHovered = false;
                }
            };
            hookHover();

            // Positioning at bottom-right working area, stacked cleanly
            var wa = Screen.PrimaryScreen.WorkingArea;
            int stackOffset = 0;
            foreach (var t in ActiveToasts)
            {
                if (!t.IsDisposed) stackOffset += t.Height + 10;
            }
            _targetY = wa.Bottom - Height - 14 - stackOffset;
            if (_targetY < wa.Top + 20) _targetY = wa.Bottom - Height - 14;
            Location = new Point(wa.Right - Width - 16, _targetY + 26);
            Opacity = 0.0;

            ActiveToasts.Add(this);

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (s, e) =>
            {
                if (Opacity < 0.98) Opacity = Math.Min(0.98, Opacity + 0.12);
                if (Top > _targetY) Top = Math.Max(_targetY, Top - 4);
                if (Opacity >= 0.98 && Top <= _targetY) _animTimer.Stop();
            };

            _autoCloseTimer = new System.Windows.Forms.Timer { Interval = 14000 };
            _autoCloseTimer.Tick += (s, e) =>
            {
                if (_isPinned || _isHovered || _txtReply.Focused)
                {
                    _autoCloseTimer.Interval = 4000;
                    return;
                }
                Close();
            };

            Shown += (s, e) =>
            {
                _animTimer.Start();
                if (!_isPinned) _autoCloseTimer.Start();
            };

            FormClosed += (s, e) =>
            {
                _animTimer.Dispose();
                _autoCloseTimer.Dispose();
                ActiveToasts.Remove(this);
                RepositionToasts();
            };
        }

        private void TriggerQuickReply(string placeholder)
        {
            string reply = _txtReply.Text.Trim();
            if (string.IsNullOrEmpty(reply) || reply == placeholder) return;

            _btnSend.Enabled = false;
            _lblStatus.ForeColor = Theme.AccentHover;
            _lblStatus.Text = "Đang gửi trả lời...";

            if (_quickReplyCallback != null)
            {
                _quickReplyCallback(_record.SenderName, _record.SenderAddress, _record.SenderPort, reply);
            }

            _lblStatus.ForeColor = Theme.Success;
            _lblStatus.Text = "Đã gửi trả lời ✓";
            _txtReply.Text = "";

            var closeSoon = new System.Windows.Forms.Timer { Interval = 1100 };
            closeSoon.Tick += (s, e) => { closeSoon.Stop(); closeSoon.Dispose(); if (!IsDisposed) Close(); };
            closeSoon.Start();
        }

        private static void RepositionToasts()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            int offset = 0;
            foreach (var t in ActiveToasts)
            {
                if (t.IsDisposed) continue;
                int y = wa.Bottom - t.Height - 14 - offset;
                if (y < wa.Top + 20) y = wa.Bottom - t.Height - 14;
                t.Top = y;
                offset += t.Height + 10;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Accent, 1.5f))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
            // Left accent bar
            using (var br = new SolidBrush(Theme.Accent))
            {
                e.Graphics.FillRectangle(br, 0, 0, 4, Height);
            }
        }
    }
}
