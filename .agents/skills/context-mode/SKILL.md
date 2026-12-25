---
name: context-mode
description: >-
  Use whenever a step counts, sums, filters, searches, or analyzes more than ~20 lines
  of data (logs, test/build output, large JSON/CSV, long files, git log/diff, web pages),
  or when checking context savings via ctx-stats / ctx-doctor / ctx-upgrade.
  Applies the "Think in Code" paradigm to keep bulky raw output out of the context window
  using local sandboxed execution and SQLite FTS5/BM25 search.
metadata:
  origin: mksglu/context-mode
---

# Context Mode — Tiết Kiệm Ngữ Cảnh Bằng Code Mode

Giữ toàn bộ output lớn (log, test, build, JSON/CSV lớn, git log, tài liệu dài) nằm ngoài cửa sổ ngữ cảnh của agent. Mọi dữ liệu và chỉ mục chạy hoàn toàn cục bộ tại `~/.context-mode` (SQLite FTS5/BM25, zero telemetry).

## Khi nào kích hoạt

- Phân tích log, kết quả test, build output, coverage report.
- Xử lý, lọc, đếm, tổng hợp dữ liệu lớn (JSON, CSV, HTML, file dài >20 dòng).
- Kiểm tra `git log`, `git diff` lớn giữa các nhánh hoặc lịch sử nhiều commit.
- Đọc tài liệu API / trang web dài cần tra cứu nhiều lần.
- Người dùng yêu cầu kiểm tra mức tiết kiệm ngữ cảnh (`ctx-stats`), kiểm tra sức khỏe cài đặt (`ctx-doctor`) hoặc nâng cấp (`ctx-upgrade`).

## Nguyên tắc cốt lõi ("Think in Code")

1. **Không đổ dữ liệu thô vào ngữ cảnh**: Tránh chạy lệnh shell hoặc đọc nguyên file dài >20 dòng chỉ để đếm, lọc, hay tìm một vài dòng lỗi.
2. **Xử lý trong sandbox, chỉ in câu trả lời**: Dùng `ctx_execute` viết đoạn script ngắn (JavaScript/Node, shell...) đọc dữ liệu tại chỗ và chỉ `console.log()` kết quả tóm tắt.
3. **Lập chỉ mục khi cần tra cứu nhiều lần**: Dùng `ctx_index` nạp file, văn bản hoặc URL vào SQLite FTS5 cục bộ, sau đó truy vấn có chọn lọc bằng `ctx_search`.
4. **Dùng công cụ chuẩn cho việc nhỏ**: Các thao tác ngắn (đọc một đoạn dòng cụ thể, chỉnh sửa file, lệnh shell output vài dòng như `git status`, `mkdir`, `mv`) chạy trực tiếp bình thường.

## 9 công cụ MCP cục bộ (`context-mode`)

| Công cụ MCP | Mục đích sử dụng |
| :--- | :--- |
| `ctx_execute` | Chạy code hoặc lệnh shell trong sandbox cục bộ; chỉ trả về phần stdout gọn (tối đa `OUTPUT_CAP`). |
| `ctx_batch` | Chạy nhiều lệnh, tự động lập chỉ mục toàn bộ output và tìm kiếm theo danh sách `queries` trong 1 lần gọi. |
| `ctx_index` | Lập chỉ mục một file, đoạn văn bản hoặc URL vào `context.db` cục bộ (chia chunk ≤ 4 KB, FTS5 Porter + Trigram). |
| `ctx_search` | Tìm kiếm BM25 + Reciprocal Rank Fusion (RRF) trên chỉ mục cục bộ và trả về đoạn trích ngắn nhất khớp truy vấn. |
| `ctx_resume` | Lấy khối trạng thái phiên (≤ 2 KB) sau khi compact ngữ cảnh hoặc đọc chi tiết 1 dòng nhật ký theo `seq`. |
| `ctx_stats` | Hiển thị báo cáo dung lượng ngữ cảnh đã tiết kiệm trong phiên và toàn thời gian. |
| `ctx_doctor` | Kiểm tra tình trạng cài đặt, runtime Node.js, Git Bash và cơ sở dữ liệu cục bộ. |
| `ctx_upgrade` | Cài đặt hoặc nâng cấp gói `context-mode` cục bộ. |
| `ctx_purge` | Xóa dữ liệu đã lập chỉ mục theo phiên, nguồn hoặc dự án. |

## Lệnh nhanh tương đương các skill tích hợp

- **Kiểm tra hệ thống (`ctx-doctor`)**: Gọi công cụ `ctx_doctor` và hiển thị nguyên bảng kết quả cho người dùng; nếu có mục lỗi, liệt kê đúng lệnh khắc phục theo thứ tự.
- **Xem thống kê tiết kiệm (`ctx-stats`)**: Gọi `ctx_stats`, hiển thị khối báo cáo nguyên vẹn trong code block để giữ thẳng cột và thêm 1 câu tóm tắt khoản tiết kiệm lớn nhất.
- **Nâng cấp (`ctx-upgrade`)**: Gọi `ctx_upgrade` (hoặc chạy `npm i -g context-mode` trên terminal). Lưu ý: **không** chạy `npx @context-mode/cli` trừ khi người dùng yêu cầu rõ Private AI Gateway (dịch vụ cloud riêng).

## Quy trình dự phòng khi MCP Server chưa kết nối

Nếu phiên hiện tại chưa tải bộ công cụ `ctx_*`, áp dụng đúng tinh thần **Code Mode** trực tiếp bằng Node.js trên Windows PowerShell 5.1 (truyền script qua single-quoted here-string để tránh lỗi escape dấu ngoặc):

```powershell
@'
const fs = require('fs');
const lines = fs.readFileSync('path/to/large.log', 'utf8').split(/\r?\n/);
const errors = lines.filter((l) => /error|fail|exception/i.test(l));
console.log({ totalLines: lines.length, errorCount: errors.length, sample: errors.slice(0, 10) });
'@ | node
```

## Lưu ý bảo trì

- Không bao giờ xóa thư mục `~/.context-mode` nếu muốn giữ lại chỉ mục dự án và lịch sử thống kê.
- Trên Windows, `context-mode` yêu cầu **Node.js >= 24.15.0** và **Git Bash** (`C:\Program Files\Git\bin\bash.exe`).
