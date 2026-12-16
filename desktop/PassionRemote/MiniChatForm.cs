using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PassionRemote
{
    internal class MiniChatForm : Form
    {
        private readonly AppConfig _config;
        private readonly Func<string> _replyAddressProvider;
        private readonly Action<string, string, int> _openRemoteCallback;
        private readonly Action<ChatRecord> _onSentRecord;
        private readonly Func<string, bool> _cloudSendOverride;

        public string PeerName { get; private set; }
        public string PeerAddress { get; private set; }
        public int PeerPort { get; private set; }

        private readonly FlowLayoutPanel _messagesFlow;
        private readonly TextBox _txtMessage;
        private readonly RoundButton _btnSend;
        private readonly Label _lblStatus;
        private readonly Label _lblHeaderSub;

        public MiniChatForm(
            AppConfig config,
            string peerName,
            string peerAddress,
            int peerPort,
            List<ChatRecord> history,
            Func<string> replyAddressProvider,
            Action<string, string, int> openRemoteCallback,
            Action<ChatRecord> onSentRecord,
            Func<string, bool> cloudSendOverride = null)
        {
            _config = config;
            PeerName = string.IsNullOrEmpty(peerName) ? peerAddress : peerName;
            PeerAddress = peerAddress;
            PeerPort = peerPort > 0 ? peerPort : config.Port;
            _replyAddressProvider = replyAddressProvider;
            _openRemoteCallback = openRemoteCallback;
            _onSentRecord = onSentRecord;
            _cloudSendOverride = cloudSendOverride;

            Text = "Nhắn tin — " + PeerName;
            Size = new Size(460, 560);
            MinimumSize = new Size(380, 420);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgRoot;
            ForeColor = Theme.TextPrimary;
            AllowDrop = true;
            Icon = Theme.CreateAppIcon();
            NativeMethods.ApplyDarkTitleBar(Handle, true);

            // Header bar
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 58,
                BackColor = Theme.BgSurface,
                Padding = new Padding(14, 8, 14, 8)
            };

            var lblTitle = new Label
            {
                Text = PeerName,
                Font = Theme.FontBold(11f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(14, 8),
                AutoSize = true
            };

            _lblHeaderSub = new Label
            {
                Text = PeerAddress + "  •  Kéo thả tệp vào đây để gửi nhanh",
                Font = Theme.FontRegular(8.3f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(14, 32),
                AutoSize = true
            };

            var btnRemote = new RoundButton
            {
                Text = "Điều khiển",
                Font = Theme.FontSemiBold(8.8f),
                NormalColor = Theme.Accent,
                HoverColor = Theme.AccentHover,
                Size = new Size(92, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(header.Width - 106, 13),
                Visible = (_openRemoteCallback != null)
            };
            btnRemote.Click += (s, e) =>
            {
                if (_openRemoteCallback != null)
                    _openRemoteCallback(PeerName, PeerAddress, PeerPort);
            };
            header.Controls.AddRange(new Control[] { lblTitle, _lblHeaderSub, btnRemote });

            // Bottom composer
            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 96,
                BackColor = Theme.BgSurface,
                Padding = new Padding(12, 8, 12, 10)
            };

            _lblStatus = new Label
            {
                Text = "Sẵn sàng gửi lời nhắn & tệp (tối đa 25 MB)",
                Font = Theme.FontRegular(8f),
                ForeColor = Theme.TextMuted,
                Location = new Point(12, 6),
                Size = new Size(420, 18)
            };

            var btnFile = new RoundButton
            {
                Text = "Tệp",
                Font = Theme.FontSemiBold(8.5f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(12, 30),
                Size = new Size(52, 36)
            };
            btnFile.Click += (s, e) => PickAndSendFile();

            var btnClip = new RoundButton
            {
                Text = "Dán",
                Font = Theme.FontSemiBold(8.5f),
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.Border,
                BorderColor = Theme.Border,
                Location = new Point(70, 30),
                Size = new Size(50, 36)
            };
            btnClip.Click += (s, e) =>
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        _txtMessage.Text = Clipboard.GetText();
                        _txtMessage.Focus();
                        _txtMessage.SelectionStart = _txtMessage.Text.Length;
                    }
                }
                catch { }
            };

            _txtMessage = new TextBox
            {
                Location = new Point(126, 30),
                Size = new Size(232, 36),
                Multiline = true,
                Font = Theme.FontRegular(10f),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
            };
            _txtMessage.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && !e.Shift)
                {
                    e.SuppressKeyPress = true;
                    SendCurrentText();
                }
            };

            _btnSend = new RoundButton
            {
                Text = "Gửi",
                Font = Theme.FontBold(9.5f),
                NormalColor = Theme.Indigo,
                HoverColor = Theme.IndigoHover,
                Location = new Point(366, 30),
                Size = new Size(66, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _btnSend.Click += (s, e) => SendCurrentText();

            footer.Resize += (s, e) =>
            {
                _btnSend.Left = footer.ClientSize.Width - _btnSend.Width - 12;
                _txtMessage.Width = Math.Max(120, _btnSend.Left - _txtMessage.Left - 8);
            };
            footer.Controls.AddRange(new Control[] { _lblStatus, btnFile, btnClip, _txtMessage, _btnSend });

            // Messages area
            _messagesFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.BgRoot,
                Padding = new Padding(12, 12, 12, 12)
            };
            _messagesFlow.Resize += (s, e) => ReflowBubbles();

            Controls.Add(_messagesFlow);
            Controls.Add(footer);
            Controls.Add(header);

            DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                    e.Effect = DragDropEffects.Copy;
            };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) SendFileAsync(files[0]);
            };

            if (history != null)
            {
                foreach (var rec in history) AppendMessageBubble(rec);
            }
        }

        public void AppendMessageBubble(ChatRecord rec)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => AppendMessageBubble(rec)));
                return;
            }

            int rowW = Math.Max(300, _messagesFlow.ClientSize.Width - 36);
            int maxBubbleW = (int)(rowW * 0.78);

            var row = new Panel
            {
                Width = rowW,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 8)
            };

            var bubble = new CardPanel
            {
                CornerRadius = 11,
                FillColor = rec.IsOutgoing ? Theme.Indigo : Theme.BgElevated,
                BorderColor = rec.IsOutgoing ? Color.FromArgb(129, 140, 248) : Theme.Border
            };

            string bodyText = rec.Text ?? "";
            Size measured = TextRenderer.MeasureText(
                bodyText,
                Theme.FontRegular(9.5f),
                new Size(maxBubbleW - 24, 2000),
                TextFormatFlags.WordBreak);

            int bubbleW = Math.Max(110, Math.Min(maxBubbleW, measured.Width + 28));
            int extraFileH = !string.IsNullOrEmpty(rec.LocalFilePath) ? 30 : 0;
            int bubbleH = measured.Height + 32 + extraFileH;
            bubble.Size = new Size(bubbleW, bubbleH);
            bubble.Location = new Point(rec.IsOutgoing ? (rowW - bubbleW) : 0, 0);

            var lblText = new Label
            {
                Text = bodyText,
                Font = Theme.FontRegular(9.5f),
                ForeColor = Color.White,
                Location = new Point(12, 8),
                Size = new Size(bubbleW - 24, measured.Height + 4),
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            lblText.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(bodyText);
                    SetStatus("Đã sao chép nội dung tin nhắn ✓", Theme.Success);
                }
                catch { }
            };
            bubble.Controls.Add(lblText);

            if (!string.IsNullOrEmpty(rec.LocalFilePath))
            {
                var btnOpen = new RoundButton
                {
                    Text = "📂 Mở thư mục tệp",
                    Font = Theme.FontSemiBold(8.2f),
                    NormalColor = Color.FromArgb(15, 23, 42),
                    HoverColor = Theme.Accent,
                    CornerRadius = 6,
                    Location = new Point(12, measured.Height + 14),
                    Size = new Size(Math.Min(150, bubbleW - 24), 24)
                };
                btnOpen.Click += (s, e) =>
                {
                    try { Process.Start("explorer.exe", "/select,\"" + rec.LocalFilePath + "\""); } catch { }
                };
                bubble.Controls.Add(btnOpen);
            }

            var lblMeta = new Label
            {
                Text = (rec.IsOutgoing ? "Bạn" : rec.SenderName) + " • " + rec.Timestamp.ToString("HH:mm"),
                Font = Theme.FontRegular(7.5f),
                ForeColor = rec.IsOutgoing ? Color.FromArgb(224, 231, 255) : Theme.TextMuted,
                Location = new Point(12, bubbleH - 18),
                Size = new Size(bubbleW - 24, 14),
                TextAlign = rec.IsOutgoing ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            bubble.Controls.Add(lblMeta);

            row.Height = bubbleH + 2;
            row.Controls.Add(bubble);
            _messagesFlow.Controls.Add(row);
            _messagesFlow.ScrollControlIntoView(row);
        }

        private void ReflowBubbles()
        {
            int rowW = Math.Max(300, _messagesFlow.ClientSize.Width - 36);
            foreach (Control row in _messagesFlow.Controls)
            {
                row.Width = rowW;
                if (row.Controls.Count > 0)
                {
                    var bubble = row.Controls[0] as CardPanel;
                    if (bubble != null && bubble.FillColor == Theme.Indigo)
                    {
                        bubble.Left = rowW - bubble.Width;
                    }
                }
            }
        }

        private void SendCurrentText()
        {
            string text = _txtMessage.Text.Trim();
            if (string.IsNullOrEmpty(text)) return;

            _txtMessage.Text = "";
            SendTextAsync(text, null);
        }

        private void SendTextAsync(string text, string overridePin)
        {
            SetStatus("Đang gửi tới " + PeerName + "...", Theme.AccentHover);

            if (_cloudSendOverride != null)
            {
                new Thread(() =>
                {
                    bool ok = _cloudSendOverride(text);
                    BeginInvoke(new Action(() =>
                    {
                        if (ok)
                        {
                            var rec = new ChatRecord
                            {
                                Id = AppConfig.GenerateId(10),
                                PeerKey = PeerAddress,
                                SenderName = _config.MachineName,
                                SenderAddress = PeerAddress,
                                SenderPort = PeerPort,
                                Text = text,
                                IsOutgoing = true,
                                Timestamp = DateTime.Now
                            };
                            AppendMessageBubble(rec);
                            if (_onSentRecord != null) _onSentRecord(rec);
                            SetStatus("Đã gửi qua Cloud Internet ✓", Theme.Success);
                        }
                        else
                        {
                            SetStatus("Lỗi gửi qua Cloud Internet.", Theme.Danger);
                        }
                    }));
                }) { IsBackground = true }.Start();
                return;
            }

            var saved = _config.FindSavedPeer(PeerAddress);
            string pin = overridePin ?? (saved != null ? saved.SavedPin : "");
            string replyAddr = _replyAddressProvider != null ? _replyAddressProvider() : NetworkHelpers.GetPrimaryLanIp();

            var t = new Thread(() =>
            {
                var res = RemoteClientSession.SendQuickMessage(_config, PeerAddress, PeerPort, pin, text, replyAddr);
                BeginInvoke(new Action(() =>
                {
                    if (res.Success)
                    {
                        if (!string.IsNullOrEmpty(pin))
                            _config.UpsertSavedPeer(res.RemoteHostId, res.RemoteHostName ?? PeerName, PeerAddress, PeerPort, pin);

                        var rec = new ChatRecord
                        {
                            Id = AppConfig.GenerateId(10),
                            PeerKey = PeerAddress,
                            SenderName = _config.MachineName,
                            SenderAddress = PeerAddress,
                            SenderPort = PeerPort,
                            Text = text,
                            IsOutgoing = true,
                            Timestamp = DateTime.Now
                        };
                        AppendMessageBubble(rec);
                        if (_onSentRecord != null) _onSentRecord(rec);
                        SetStatus("Đã gửi ✓", Theme.Success);
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, PeerName, PeerAddress, "Máy nhận yêu cầu mã PIN để nhận tin nhắn:");
                        if (!string.IsNullOrEmpty(entered))
                        {
                            SendTextAsync(text, entered);
                        }
                        else
                        {
                            SetStatus("Đã hủy gửi (cần mã PIN).", Theme.Warning);
                        }
                    }
                    else
                    {
                        SetStatus("Lỗi gửi: " + res.ErrorMessage, Theme.Danger);
                    }
                }));
            }) { IsBackground = true };
            t.Start();
        }

        private void PickAndSendFile()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Chọn tệp gửi nhanh (tối đa 25 MB)";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    SendFileAsync(ofd.FileName, null);
                }
            }
        }

        private void SendFileAsync(string filePath, string overridePin = null)
        {
            SetStatus("Đang gửi tệp " + Path.GetFileName(filePath) + "...", Theme.AccentHover);
            var saved = _config.FindSavedPeer(PeerAddress);
            string pin = overridePin ?? (saved != null ? saved.SavedPin : "");
            string replyAddr = _replyAddressProvider != null ? _replyAddressProvider() : NetworkHelpers.GetPrimaryLanIp();

            var t = new Thread(() =>
            {
                var res = RemoteClientSession.SendQuickFile(_config, PeerAddress, PeerPort, pin, filePath, replyAddr);
                BeginInvoke(new Action(() =>
                {
                    if (res.Success)
                    {
                        if (!string.IsNullOrEmpty(pin))
                            _config.UpsertSavedPeer(res.RemoteHostId, res.RemoteHostName ?? PeerName, PeerAddress, PeerPort, pin);

                        var rec = new ChatRecord
                        {
                            Id = AppConfig.GenerateId(10),
                            PeerKey = PeerAddress,
                            SenderName = _config.MachineName,
                            SenderAddress = PeerAddress,
                            SenderPort = PeerPort,
                            Text = "Đã gửi tệp: " + Path.GetFileName(filePath),
                            FileName = Path.GetFileName(filePath),
                            LocalFilePath = filePath,
                            IsOutgoing = true,
                            Timestamp = DateTime.Now
                        };
                        AppendMessageBubble(rec);
                        if (_onSentRecord != null) _onSentRecord(rec);
                        SetStatus("Đã gửi tệp thành công ✓", Theme.Success);
                    }
                    else if (res.WrongPinOrAuthRequired)
                    {
                        string entered = PinPromptDialog.Show(this, PeerName, PeerAddress, "Nhập mã PIN máy đích để gửi tệp:");
                        if (!string.IsNullOrEmpty(entered))
                            SendFileAsync(filePath, entered);
                    }
                    else
                    {
                        SetStatus("Lỗi gửi tệp: " + res.ErrorMessage, Theme.Danger);
                    }
                }));
            }) { IsBackground = true };
            t.Start();
        }

        private void SetStatus(string msg, Color color)
        {
            if (IsDisposed) return;
            _lblStatus.ForeColor = color;
            _lblStatus.Text = msg;
        }
    }
}
