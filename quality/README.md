# Kiểm tra Galaxy v4

Trên Windows x64, cần .NET 10 SDK, Python 3.10 trở lên và SQL Server LocalDB.
Dùng instance kiểm thử riêng vì các ca tích hợp tạo dữ liệu thử nghiệm.
Chạy từ thư mục gốc dự án bằng PowerShell.

```powershell
git config --local core.hooksPath .githooks
sqllocaldb start MSSQLLocalDB
$env:CINEMA_CHAT_TEST_SERVER = '(localdb)\MSSQLLocalDB'
python quality/check.py verify
```

Hook pre-commit kiểm tra khoảng trắng, XML, khóa tài nguyên, mã màu, một số cặp tương phản và thuộc tính animation. Hook pre-push cho v4, main, develop chạy cùng lệnh verify như workflow Windows. Lệnh yêu cầu build Release, kiểm tra NuGet, kiểm thử nghiệp vụ và WPF không có ca bỏ qua, độ phủ dòng tối thiểu 85% theo từng tệp đã chọn.

## Điều kiện còn phải xác minh riêng trước khi push

Kết quả verify chỉ bao gồm các bước tự động kể trên. Lưu bằng chứng theo đúng commit được thử.

- So sánh ảnh với ảnh chuẩn đã duyệt ở 1440 và 390 cho ba chủ đề phim. Sai khác tối đa 1%. Kiểm tra co giãn 360–1920, hai chế độ màu, bàn phím, trình đọc màn hình, độ tương phản và chế độ giảm chuyển động.
- Chạy hai khách đồng thời chọn một ghế và hoàn tất hành trình đặt vé, combo, thanh toán, nhận QR, hoàn vé. Xác minh giữ ghế hết hạn, mất kết nối và nhấn xác nhận liên tiếp.
- Đo riêng 5 giây trang chủ, chuyển sang phim và thu phóng sơ đồ 150 ghế. Trung bình ít nhất 55 FPS, p95 tối đa 25 ms, không có khung trên 100 ms. Khi giảm hiệu năng CPU 4 lần, yêu cầu trung bình 30 FPS và 1% low ít nhất 25 FPS.
- Quét mã nguồn, bí mật, đầu vào tìm kiếm và chat. Kiểm tra cấu hình bảo vệ nhánh trên GitHub.
- WPF dùng Windows UI Automation và công cụ đo khung hình Windows. Các chỉ số web, Playwright và axe trên DOM cần bề mặt web tương ứng hoặc tiêu chí thay thế được duyệt. Không ghi đạt khi chưa có kết quả.
