# PassionRemote v2.3.0 — Quản lý Máy MC & Trợ lí, Chụp Đa Màn Hình & Tự Cập Nhật 1 Chạm

Gồm **2 file `.exe` độc lập (~294 KB mỗi file, không cần cài đặt, không cần Tailscale)** chạy trực tiếp trên Windows 10/11:

- 💠 **[PassionRemote_Host.exe](../../PassionRemote_Host.exe)** — **Host Chủ** (giao diện hiện đại **Carbon Graphite + Ice Cyan**, phân loại 2 menu **Máy MC** & **Trợ lí**)
- 🟢 **[PassionRemote_Client.exe](../../PassionRemote_Client.exe)** — **Máy Con LAN / MC / Trợ lí** (giao diện **Xanh Lá Nhẹ**, 1 chiều, nút `↻ Cập nhật`, mã ẩn `PS8386`)

---

## Tính năng nổi bật bản v2.3.0

1. **Giao diện Host hiện đại (Carbon Graphite + Ice Cyan)**:
   - Tông màu đen than sạch sang trọng (`#09090B` / `#111114`), viền hairline tinh tế và điểm nhấn xanh băng (`#0EA5E9` / `#38BDF8`) kết hợp font tiêu đề **Bahnschrift** sắc nét, thu phóng cửa sổ tự do ở mọi mức DPI.

2. **Phân loại riêng 2 nhóm: `Máy MC` và `Máy Trợ lí`**:
   - **2 menu riêng biệt** trên thanh bên trái Host: **`Máy MC`** và **`Trợ lí`**.
   - Chọn bất kỳ máy con nào → bấm 1 chạm **`[ Máy MC ]`** hoặc **`[ Máy Trợ lí ]`** ngay trên khung chi tiết để phân loại (lưu bền vững theo `MachineId`).
   - Tab **`Giám sát`** cũng tách rõ 2 khu vực **MÁY MC** và **MÁY TRỢ LÍ** kèm bộ lọc nhanh `[ Tất cả máy | Chỉ Máy MC | Chỉ Trợ lí ]`.
   - Tab **`Tin nhắn`** hỗ trợ gửi riêng cho **Tất cả Máy MC**, **Tất cả Máy Trợ lí**, hoặc **Tất cả máy Online**.

3. **Chụp trọn bộ 2+ màn hình cho máy MC đa màn hình**:
   - Khi máy con có **2 màn hình trở lên**, ảnh chụp Giám sát tự động chụp **toàn bộ Virtual Desktop** (ghép cả **M1** và **M2** cạnh nhau rõ nét kèm đường ngăn & nhãn `M1`/`M2`, tối đa `1600px` ngang). Thẻ giám sát của máy 2 màn tự mở rộng để nhìn rõ cả 2 màn.

4. **Tự cập nhật 1 chạm — Không bao giờ phải copy file thủ công sang máy Client nữa!**:
   - **Từ máy Host**:
     - Bấm **`↑ Cập nhật Client`** trên từng máy, HOẶC vào **Cài đặt → `↑ Cập nhật TẤT CẢ máy con`** (trên LAN đẩy thẳng file mới qua TCP chỉ mất ~1 giây; máy ở xa qua Internet tự tải từ GitHub Raw). Máy con tự thay file `.exe` và khởi động lại ngầm trong **2 giây**.
     - Bấm **`↻ Cập nhật máy Host này`** để tự tải bản Host mới nhất từ GitHub.
   - **Trên máy Client**: Bấm nút **`↻ Cập nhật`** góc trên bên phải để tự tải bản mới nhất từ GitHub & khởi động lại ngay.
   - *(Lưu ý: Cần chép bản **v2.3.0** này sang các máy Client **1 lần cuối cùng** để các máy có sẵn tính năng tự cập nhật; từ bản v2.4+ trở đi chỉ cần bấm nút cập nhật trên Host là xong!)*

5. **Pass Đặc Biệt (`PS8386`) & Thông báo gọn tự mờ sau 2 giây**:
   - Nhập `PS8386` vào **`★ Nhập Pass Chủ`** trên Host để điều khiển/chụp ảnh/khóa/cập nhật mọi máy con không cần xin PIN từng máy.
   - Thông báo tin nhắn bên máy MC hiện gọn (`298 × 108px`), tự mờ dần sau ~2,2 giây.
   - Mã ẩn mở tạm giao diện Host trên máy Client: **`Ctrl + Shift + Alt + A`** hoặc bấm 5 lần dòng phiên bản → nhập **`PS8386`**.
