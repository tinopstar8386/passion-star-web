# Custom Date & Time Picker UI/UX Rule

- **Không bao giờ sử dụng** các thẻ input ngày/giờ mặc định của trình duyệt (`<input type="date">`, `<input type="time">`, `<input type="datetime-local">`, `<input type="month">`, `<input type="week">`) trong bất kỳ ứng dụng web nào thuộc workspace `z:\Passion Star Code`.
- Luôn xây dựng hoặc tái sử dụng **Custom Date & Time Picker Popover / Sheet** chuyên nghiệp với:
  - Giao diện đồng bộ Dark/Light theme của sản phẩm.
  - Phím chọn nhanh (Hôm nay, Ngày mai, +3 ngày, Cuối tuần, Xóa).
  - Lịch tháng tùy chỉnh chuẩn tuần Việt Nam (`T2 → CN`), có hiệu ứng chuyển động mượt và tự căn vị trí không bị tràn khung nhìn.
  - Bộ chọn giờ 24h trực quan (preset khung giờ nhanh + chọn giờ/phút rõ ràng, không bị cắt chữ `AM/PM`).
  - Hỗ trợ cảm ứng tốt trên iPhone/Mobile (bottom sheet hoặc modal gọn gàng).
