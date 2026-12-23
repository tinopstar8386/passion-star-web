using System.Drawing;
using System.Windows.Forms;
using QRCoder;

namespace PassionLedShow;

public sealed class QrDialog : Form
{
    public QrDialog(string lanUrl)
    {
        Text = "Quét mã QR để điều khiển LED Show (Wi-Fi 0ms)";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(12, 18, 34);
        ForeColor = Color.FromArgb(248, 250, 252);
        ClientSize = new Size(420, 500);
        TopMost = true;

        var title = new Label
        {
            Text = "📱 QUÉT BẰNG ĐIỆN THOẠI CÙNG WI-FI",
            Font = new Font("Segoe UI", 12, FontStyle.Bold),
            ForeColor = Color.FromArgb(253, 224, 71),
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Top,
            Height = 44
        };

        var pic = new PictureBox
        {
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.White,
            Size = new Size(276, 276),
            Location = new Point(72, 54)
        };

        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(lanUrl, QRCodeGenerator.ECCLevel.M);
            var qr = new PngByteQRCode(data);
            var pngBytes = qr.GetGraphic(10);
            using var ms = new MemoryStream(pngBytes);
            pic.Image = new Bitmap(ms);
        }
        catch { }

        var lblUrl = new TextBox
        {
            Text = lanUrl,
            ReadOnly = true,
            TextAlign = HorizontalAlignment.Center,
            Font = new Font("Consolas", 12, FontStyle.Bold),
            BackColor = Color.FromArgb(22, 31, 52),
            ForeColor = Color.FromArgb(110, 231, 183),
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(32, 346),
            Size = new Size(356, 30)
        };

        var hint = new Label
        {
            Text = "Mọi điều chỉnh trên điện thoại sẽ đồng bộ NGAY LẬP TỨC (0ms)\nkhông cần chờ Firebase, không lo lỗi 429!\n(Nếu điện thoại không vào được, hãy chạy file MoCongWiFi_LAN.bat 1 lần)",
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = Color.FromArgb(148, 163, 184),
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(16, 384),
            Size = new Size(388, 56)
        };

        var btnCopy = new Button
        {
            Text = "📋 Sao chép Link",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(16, 185, 129),
            ForeColor = Color.FromArgb(2, 44, 34),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Location = new Point(72, 448),
            Size = new Size(135, 36),
            Cursor = Cursors.Hand
        };
        btnCopy.FlatAppearance.BorderSize = 0;
        btnCopy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(lanUrl);
                btnCopy.Text = "✓ Đã sao chép!";
            }
            catch { }
        };

        var btnClose = new Button
        {
            Text = "Đóng",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(30, 41, 59),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Location = new Point(220, 448),
            Size = new Size(128, 36),
            Cursor = Cursors.Hand
        };
        btnClose.FlatAppearance.BorderColor = Color.FromArgb(71, 85, 105);
        btnClose.Click += (_, _) => Close();

        Controls.AddRange([title, pic, lblUrl, hint, btnCopy, btnClose]);
    }
}
