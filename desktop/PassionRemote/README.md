# PassionRemote — App Điều Khiển & Nhắn Tin Máy Tính (1 File `.exe`)

Ứng dụng gọn nhẹ (~150 KB, **không cần cài đặt**, chạy trực tiếp trên mọi máy Windows 10/11) giúp bạn:

1. **Điều khiển máy tính từ xa cực mượt (không bị bóp tốc độ như AnyViewer)**:
   - **Cùng mạng Wi-Fi / LAN**: Tự động tìm thấy các máy chạy `PassionRemote.exe` sau 1–3 giây, kết nối TCP trực tiếp máy-tới-máy (độ trễ chỉ ~5–15ms, 30–45 FPS).
   - **Khác mạng qua Internet / 4G**: Bấm 1 nút **"Bật Internet"** để mở đường hầm Cloudflare Edge (có máy chủ ngay tại Hà Nội & TP.HCM), không cần mở port modem, không cần tài khoản, không giới hạn tốc độ.
   - **Tối ưu Dirty-Tile + ACK Pacing**: Chỉ gửi những vùng màn hình thực sự thay đổi (0 KB/s khi đứng yên) và không bị dồn độ trễ trên mạng yếu.
   - **Đầy đủ tính năng**: Đa màn hình, 3 mức chất lượng (`Siêu mượt LAN`, `Cân bằng`, `Tiết kiệm 4G`), đồng bộ Clipboard 2 chiều, phím tắt nhanh (`Win+D`, `Alt+Tab`, `Task Manager`, `Khóa máy`), toàn màn hình `F11`, bảo mật mã PIN + mã hóa AES-256-CBC.

2. **Gửi lời nhắn nhỏ & tệp nhanh giữa các máy**:
   - Chạy ngầm ở **khay hệ thống (System Tray)** — gửi/nhận tin nhắn ngay cả khi không mở màn hình remote.
   - **Thông báo nổi góc màn hình (Toast)**: Kèm tiếng ting nhẹ, **ô trả lời nhanh ngay trên thông báo**, nút **Ghim** giữ trên màn hình như ghi chú dán (Sticky Note), không cướp con trỏ chuột/bàn phím khi bạn đang gõ.
   - **Khung Chat mini 2 chiều**: Hỗ trợ dán nhanh clipboard và kéo thả gửi tệp (tối đa 25 MB).

## Cách sử dụng nhanh

1. Chép duy nhất 1 file **`PassionRemote.exe`** sang các máy tính Windows cần kết nối rồi mở lên.
   - Nếu Windows Firewall hỏi lần đầu, bấm **Allow access** (cho phép mạng Private/Public) để kết nối LAN hoạt động mượt nhất.
2. **Trong cùng Wi-Fi / LAN**:
   - Các máy đang mở `PassionRemote.exe` sẽ tự hiện trong danh sách.
   - Bấm **Điều khiển** (nhập mã PIN 6 số 1 lần đầu, các lần sau tự nhớ) hoặc bấm **Nhắn tin** / gõ ở thanh **Gửi lời nhắn nhanh** phía dưới.
3. **Khác mạng (qua Internet / 4G)**:
   - Trên máy cần được điều khiển, bấm **"Bật Internet"** (lần đầu tiên sẽ tự tải `cloudflared.exe` chính chủ từ Cloudflare trong vài giây).
   - Bấm **"Chép Link + PIN"** gửi sang máy kia.
   - Trên máy điều khiển, dán link `https://xxx.trycloudflare.com` + mã PIN vào thanh kết nối rồi bấm **Điều khiển** hoặc **Nhắn tin**.

## Tự biên dịch lại từ mã nguồn

Chạy PowerShell trong thư mục gốc repo:

```powershell
powershell -ExecutionPolicy Bypass -File "desktop\PassionRemote\build.ps1"
```

Chạy kiểm thử tự động toàn bộ hệ thống (Crypto, TCP, WebSocket, Remote Frame, Chat, File Transfer):

```powershell
.\PassionRemote.exe --self-test
```
