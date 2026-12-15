# Workspace Rules — Passion Star Code

## Auto Git Commit & Push

- Sau khi hoàn tất chỉnh sửa và kiểm thử bất kỳ file nào trong workspace `z:\Passion Star Code`, luôn tự động chạy `git add`, `git commit` (với thông điệp rõ ràng, chuẩn Conventional Commits) và `git push` lên nhánh từ xa (`origin`) ngay lập tức mà **không cần hỏi lại người dùng**.
- Không bao giờ stage hoặc commit các thư mục/file tạm (`.tmp_*`, `temp_frames`, `node_modules`, `.codegraph`, `*.bak`, `*.tmp`).
- Nếu `git push` bị từ chối do nhánh remote có commit mới hơn, thực hiện `git pull --rebase` rồi push lại (nếu có conflict thì dừng và báo người dùng).

## Custom Date & Time Picker UI/UX

- **Không bao giờ sử dụng** form ngày/tháng/giờ mặc định của trình duyệt (`<input type="date">`, `<input type="time">`, `<input type="datetime-local">`).
- Mọi trường chọn ngày, deadline hoặc giờ nhắc đều phải dùng **Custom Date & Time Picker** có UI/UX chuyên nghiệp, đồng bộ Dark/Light Mode, phím chọn nhanh, lịch tuần `T2 → CN` và chọn giờ 24h mượt trên cả desktop lẫn iPhone.

## Custom Select / Dropdown UI/UX

- **Không bao giờ sử dụng** mục xổ ra `<select>` mặc định của trình duyệt.
- Mọi ô chọn xổ ra (danh mục, trạng thái, ưu tiên, lặp lại, bộ lọc, giờ/phút...) đều phải dùng **Custom Dropdown Popover** có bo góc mềm, chấm màu/icon, dấu tick, hiệu ứng mở/đóng mượt, đồng bộ Dark/Light Mode và trượt dạng Bottom Sheet trên iPhone.
