# Manual SQL Server test cases

Sử dụng **bản copy database non-production** (hoặc khóa học test nháp) có đầy đủ bảng và Stored Procedure của phần mềm GPLX gốc. Ứng dụng không tự tạo hay sửa cấu trúc database.

1. **Kết nối & Discovery**: Nhập thông tin SQL Server, chọn Database và bấm **1. Kết nối & Discover DB** → trạng thái báo `Compatibility: READY`, tải được danh sách khóa học và bảng **Tra cứu lịch**.
2. **Tra cứu lịch xuyên khóa học (Tab 1)**:
   - Mở sub-tab **Bảng lịch Tổng quát**, **Lịch theo từng Giáo viên**, **Lịch theo từng Xe tập**.
   - Chọn 1 khóa học ở cột trái → khung giờ của khóa tự điền vào ô lọc Từ/Đến, các GV và Xe đang bận ở khóa khác hiển thị rõ `BẬN DẠY XE` / `ĐANG KẸT LỊCH` kèm mã khóa bị trùng.
3. **Biên ngày khớp Stored Procedure gốc**:
   - Thử dòng có `NgayBD` đúng bằng `00:00:00` ngày khai giảng (`NgayKG`) → báo `ERROR` và nhắc nhập giờ `> 00:00` (ví dụ `08:00`).
   - Thử dòng có `NgayKT` lúc `17:00` ngày bế giảng (`NgayBG`) → hợp lệ (`VALID`).
   - Thử dòng có `NgayKT` vượt `23:59:59` ngày bế giảng → báo `ERROR`.
4. **Tài nguyên không hợp lệ**: Mã GV/Xe không tồn tại, đang ngưng hoạt động (`TrangThai = 0`), hoặc chưa gán vào khóa học (`IsKhoaHoc... = 1`) → báo `ERROR`.
5. **Trùng lịch & Quy tắc nửa mở**:
   - Hai dòng liền kề `08:00–09:00` và `09:00–10:00` → cả hai đều `VALID`.
   - Hai dòng trùng xe (trong cùng file hoặc trùng với khóa khác trong DB) → báo `ERROR` kèm mã khóa và khung giờ trùng.
   - Một giáo viên đã có **lịch làm việc** bên `dbo.KhoaHoc_GiaoVien` (`IsKhoaHocGiaoVien = 0`) cho cùng khóa học → **KHÔNG** bị báo trùng giả khi phân lịch xe (`VALID`).
   - Hai dòng cùng Giáo viên khác Xe trùng giờ: khi bật `"Chặn 1 GV dạy 2 xe trùng giờ"` → báo `ERROR` (khóa nút Ghi); khi tắt → báo `WARNING` (cho phép xác nhận ghi nếu xe không trùng).
6. **Chỉnh sửa trực tiếp & Nguyên tắc All-or-Nothing**:
   - Có ít nhất 1 dòng `ERROR` hoặc `PENDING` → nút **3. Ghi vào Database** bị khóa.
   - Khi batch đã `VALID`, thử sửa trực tiếp 1 ô trên lưới → dòng đó lập tức chuyển về `PENDING` và khóa nút **Ghi** cho đến khi bấm **2. Kiểm tra Batch** lại.
7. **Tạo nhanh & Xuất/Nhập Excel**:
   - Bấm **Xuất Excel mẫu** → mở file `.xlsx` kiểm tra có sheet `PhanLichXe` và sheet `DanhMucKhoaHoc`, nhập thêm dòng rồi **Import Excel** lại thành công.
   - Bấm **⚡ Tự ghép GV & Xe đang RẢNH của khóa** → chỉ những GV và Xe chưa bận lịch trong khung giờ mới được ghép cặp.
8. **Ghi vào Database & Rollback an toàn**:
   - Bấm **Hủy (No)** ở hộp thoại xác nhận → không có bản ghi nào được thêm vào DB.
   - Xác nhận **Yes** trên DB test → các dòng được thêm vào `dbo.KhoaHoc_XeTap` với `IsKhoaHocXeTap = 0`, `TrangThai = 1`, `TenGV` lấy chuẩn từ `dbo.GiaoVien`, đồng thời danh sách lịch khóa học và lịch toàn hệ thống tự động cập nhật mới.
