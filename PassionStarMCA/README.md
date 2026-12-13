# PassionStar MCA — Phần mềm Bắt Quà & Tính Điểm TikTok Group Live

Phần mềm Windows (`.exe`) giúp bắt quà trực tiếp từ phòng TikTok LIVE và tính điểm theo 4 chế độ Group Live phổ biến, tích hợp sẵn Overlay nền trong suốt cho **OBS Studio** và **TikTok LIVE Studio**.

---

## 1. Cách mở phần mềm

Mở trực tiếp file:
`dist\PassionStarMCA.exe`

*(Yêu cầu Windows 10/11 có sẵn .NET 8 Desktop Runtime & Microsoft Edge WebView2 Runtime — đã cài sẵn trên máy của bạn.)*

---

## 2. Cách bắt quà phòng TikTok LIVE

1. Trên thanh trên cùng của phần mềm, nhập `@id_kenh` (ví dụ `@passionstar`) hoặc dán link `https://www.tiktok.com/@id_kenh/live`.
2. Bấm **Mở phòng LIVE**.
3. Phần mềm tự động chia đôi màn hình và kích hoạt **3 lớp bắt quà song song**:
   - **Lớp 1 (WebSocket Protobuf):** Bắt trực tiếp gói tin nhị phân của TikTok LIVE -> lấy chính xác 100% `GiftId`, tên quà, giá trị Xu/Kim cương, ảnh quà, combo `groupId` (không đếm trùng, không sót).
   - **Lớp 2 (HTTP Catalog & Poll):** Tự động nạp toàn bộ danh mục quà của phòng LIVE (`/webcast/gift/list/`) kèm giá trị xu và icon gốc.
   - **Lớp 3 (DOM Watcher dự phòng):** Tự động bắt quà trên giao diện phòng LIVE nếu phòng dùng luồng đặc biệt.
4. Bấm **🔇 Đang tắt tiếng** để tắt/bật âm thanh phòng LIVE (mặc định tắt tiếng để không bị vọng âm khi stream).
5. Khi đã xác nhận trạng thái xanh ở thanh trên cùng, bạn có thể bấm **Bảng điều khiển** để mở toàn màn hình điều khiển — phòng LIVE vẫn chạy ngầm và bắt quà liên tục 100%.

---

## 3. Link Overlay cho OBS Studio / TikTok LIVE Studio

Trong OBS Studio, chọn **Add Source → Browser**, dán một trong 4 đường dẫn sau (nền đã làm trong suốt sẵn):

| Chế độ | Link Browser Source | Kích thước gợi ý |
|---|---|---|
| **PK Nhiều Idol / BXH** | `http://127.0.0.1:5888/overlay/pk-multi` | `420 × 600` |
| **PK 2 Phe Thanh Máu** | `http://127.0.0.1:5888/overlay/pk-battle` | `900 × 150` |
| **Nhảy Sticker (Hàng chờ)** | `http://127.0.0.1:5888/overlay/sticker-dance` | `400 × 550` |
| **Đấu Lôi Đài** | `http://127.0.0.1:5888/overlay/arena` | `760 × 220` |

---

## 4. Dữ liệu & Báo cáo

- Toàn bộ cấu hình Idol, luật Sticker và danh mục quà được tự động lưu trong `dist\data\`.
- Nhật ký quà từng ngày được ghi liên tục vào `dist\data\sessions\YYYY-MM-DD.jsonl`.
## 5. Chống treo 8–12 tiếng & Luồng dự phòng (v1.1)

- **⚡ Chế độ Siêu Nhẹ (Mặc định BẬT):** Nút `⚡ Siêu nhẹ: BẬT` trên thanh trên cùng tự động chặn toàn bộ luồng video livestream (`.flv`, `.m3u8`, `.mp4`, hiệu ứng 3D `.svga`) nhưng giữ nguyên ống WebSocket quà/chat → giảm ~85% RAM/CPU, không lo đứng web khi live dài. Nếu muốn xem hình phòng LIVE bình thường, bấm nút đó để chuyển sang `🎬 Xem video: BẬT`.
- **🛡️ Watchdog Nhịp tim & Tự hồi phục:** Nếu quá 25 giây không nhận được bất kỳ gói tin/nhịp tim nào từ phòng LIVE, app tự động hiện thanh cảnh báo đỏ + phát tiếng bíp + tự tải lại phòng LIVE ngầm.
- **🔌 Luồng dự phòng Direct WebSocket (Không cần mở web):** Vào **Tab 6 → Luồng dự phòng Direct WebSocket**, nhập địa chỉ TikFinity Desktop (`ws://localhost:21213/`) hoặc EulerStream/Relay WS. Có thể chạy **độc lập không mở web TikTok** hoặc chạy **song song với WebView2** (tự động khử trùng, không bao giờ cộng điểm 2 lần).
