# PassionRemote v2 — Hệ thống Điều khiển 1 Chiều & Nhắn tin Nhanh (Host + Client)

Gồm **2 file `.exe` độc lập (~220 KB mỗi file, không cần cài đặt)** chạy trực tiếp trên Windows 10/11:

1. **[PassionRemote_Host.exe](../../PassionRemote_Host.exe)** — **File Host Chủ (Máy quản lý của bạn)**
   - Có **Menu Thiết bị (Devices)** chuyên nghiệp 2 cột (tìm kiếm thiết bị, nhóm `Thiết bị của tôi` & `Kết nối gần đây`, hiển thị **Tên gợi nhớ** + **Mã thiết bị 9 số** `XXX XXX XXX`).
   - Đầy đủ chức năng cho thiết bị đang chọn:
     - **Điều khiển 1 chạm** (*One-click control*)
     - **Xem màn hình** (*View screen* — chế độ **chỉ xem**, không gửi chuột/phím làm phiền máy con; có nút chuyển sang Điều khiển khi cần)
     - **Gửi tệp** (*File transfer*) + **Khung kéo-thả tệp trực tiếp** ở cuối màn hình
     - **Nhắn tin nhanh** (hiện thông báo nổi góc màn hình kèm tiếng ting & ô trả lời nhanh)
     - **Gửi Clipboard** (đồng bộ clipboard 1 chạm sang máy con)
     - **Thuộc tính** (*Properties* — xem OS/màn hình/uptime trực tiếp, **đổi tên gợi nhớ**, sửa IP/PIN, ghim hoặc xóa)
     - **Khóa màn hình (Lock)** & **Nguồn (Power)**: Khởi động lại, Tắt máy, Đăng xuất từ xa
   - **Bảo vệ 1 chiều**: Mặc định máy Host Chủ **chặn điều khiển ngược** từ các máy con (chỉ cho phép nhận tin nhắn trả lời).

2. **[PassionRemote_Client.exe](../../PassionRemote_Client.exe)** — **File Máy Kết Nối (Chép lên các máy LAN / nhân viên)**
   - **Chỉ 1 chiều**: Chỉ hiển thị tên gợi nhớ (cho phép đổi tên), Mã ID 9 số, IP LAN, Mã PIN, bật Internet (nếu dùng khác mạng) và nhận/trả lời tin nhắn từ Host Chủ. **Không có chức năng điều khiển máy khác**.
   - **Mã ẩn mở khóa quyền Host Chủ (dự phòng khi bạn mượn máy LAN để chỉnh)**:
     - Nhấn tổ hợp phím ẩn **`Ctrl + Shift + Alt + A`** hoặc bấm **5 lần liên tiếp** vào dòng chữ **`PassionRemote Client v2.0`** ở cuối cửa sổ.
     - Nhập mã bí mật: **`PS8386`** (mã được kiểm tra qua hash SHA-256).
     - Ngay lập tức mở khóa toàn bộ giao diện **Host Chủ** tạm thời ngay trên máy LAN đó. Khi bấm nút **Khóa** hoặc đóng cửa sổ quản trị, máy tự động quay về chế độ **Máy Con 1 chiều** (không lưu quyền Admin).

## Đổi tên gợi nhớ cho máy tính
- **Trên máy con (`PassionRemote_Client.exe`)**: Bấm nút **Đổi tên** → tên mới sẽ tự phát lên máy Host Chủ ngay lập tức.
- **Trên máy Host Chủ (`PassionRemote_Host.exe`)**: Chọn bất kỳ thiết bị nào → bấm nút **Đổi tên** cạnh tên thiết bị (hoặc vào **Thuộc tính**) để đặt tên gợi nhớ riêng (ví dụ `BEE - DESKTOP`, `LIVE 01`). Tên gợi nhớ và mã PIN được lưu theo `MachineId`, giữ nguyên kể cả khi IP LAN thay đổi.

## Tự biên dịch lại & kiểm thử tự động

```powershell
powershell -ExecutionPolicy Bypass -File "desktop\PassionRemote\build.ps1"
.\PassionRemote_Host.exe --self-test
.\PassionRemote_Client.exe --self-test
```
