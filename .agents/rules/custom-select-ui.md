# Custom Select / Dropdown UI/UX Rule

- **Không bao giờ sử dụng** thẻ `<select>` xổ ra mặc định của trình duyệt trong bất kỳ ứng dụng web nào thuộc workspace `z:\Passion Star Code`.
- Mọi ô chọn xổ ra (trạng thái, ưu tiên, danh mục, lặp lại, bộ lọc, giờ/phút...) đều phải dùng **Custom Dropdown / Popover Select** (hoặc segmented pills) có UI/UX chuyên nghiệp:
  - Đồng bộ hoàn toàn Dark/Light Mode (bo góc mềm, viền hairline, đổ bóng nổi tinh tế, không có viền đen/highlight xanh gắt mặc định của OS).
  - Hiệu ứng mở/đóng mượt (`opacity` + `transform` scale/slide), có chấm màu / icon trực quan và dấu tick mục đang chọn.
  - Tự căn vị trí không tràn khung nhìn trên Desktop, và trượt lên dạng **Bottom Sheet** thân thiện ngón tay trên iPhone/Mobile.
