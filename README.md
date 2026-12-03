# Cinema POS — Bỏng Ngô Desktop

Hệ thống bán vé và bắp nước tại quầy cho rạp chiếu phim, viết bằng **C# .NET 10**. Gồm ứng dụng Desktop **WPF** dùng chung cho 3 vai trò (nhân viên bán hàng, quản lý rạp, quản lý khu vực), một **ASP.NET Core Web API** và cơ sở dữ liệu **SQL Server**.

Đặc tả nghiệp vụ: `Cinema_POS_SRS_v2_Tinh_Gon.docx` (SRS v2.0). Các mã như `POS-06`, `BR-02`, `TC-04` trong code và tài liệu này lấy theo đặc tả đó.

> Thanh toán QR / thẻ là **mô phỏng** (Demo Payment), không kết nối cổng thanh toán thật. Rạp HN02, HN03 dùng **dữ liệu demo** để minh họa báo cáo khu vực.

---

## Mục lục

1. [Kiến trúc](#1-kiến-trúc)
2. [Cấu trúc thư mục](#2-cấu-trúc-thư-mục)
3. [Cài đặt và chạy](#3-cài-đặt-và-chạy)
4. [Dữ liệu demo](#4-dữ-liệu-demo)
5. [Chức năng đã làm](#5-chức-năng-đã-làm)
6. [Các điểm thiết kế quan trọng](#6-các-điểm-thiết-kế-quan-trọng)
7. [Danh sách API](#7-danh-sách-api)
8. [Kiểm thử nghiệm thu](#8-kiểm-thử-nghiệm-thu)
9. [Quy ước phát triển](#9-quy-ước-phát-triển)
10. [Hạn chế và việc còn lại](#10-hạn-chế-và-việc-còn-lại)

---

## 1. Kiến trúc

```text
┌─────────────────────────────┐      HTTPS/HTTP + JWT      ┌──────────────────────────┐     EF Core     ┌────────────┐
│ CinemaPOS.Desktop (WPF)     │ ─────────────────────────▶ │ CinemaPOS.Api            │ ──────────────▶ │ SQL Server │
│  · Màn POS (BOX / CON)      │ ◀───────────────────────── │  · Đăng nhập, phân quyền │                 └────────────┘
│  · Màn Quản lý rạp          │        JSON (DTO)          │  · Giữ ghế, tính giá     │
│  · Màn Quản lý khu vực      │                            │  · Thanh toán, báo cáo   │
└─────────────────────────────┘                            └──────────────────────────┘
              ▲                                                         ▲
              └──────────── CinemaPOS.Shared (DTO, hằng số dùng chung) ─┘
```

- **Mọi quy tắc nghiệp vụ nằm ở API**: giá vé, quyền, giữ ghế, tồn kho, ưu đãi. App WPF chỉ hiển thị và gửi yêu cầu; quyền được kiểm tra ở backend chứ không chỉ ẩn nút (mục 2.2 spec).
- App không kết nối thẳng vào database.
- `cinemaId`, `regionId`, `terminalId` luôn lấy từ **token đăng nhập**, không lấy từ dữ liệu app gửi lên.

| Thành phần | Công nghệ |
| --- | --- |
| Desktop | WPF (.NET 10), MVVM với CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting (DI, cấu hình) |
| API | ASP.NET Core Web API (.NET 10), JWT Bearer, BCrypt |
| Dữ liệu | SQL Server 2022 (Express/Developer), Entity Framework Core 10 code-first |
| Kiểm thử | xUnit |

## 2. Cấu trúc thư mục

```text
Cinema_Desktop/
├── CinemaPOS.slnx
├── CinemaPOS.Shared/            DTO + hằng số dùng chung (Roles, PaymentMethods)
├── CinemaPOS.Api/
│   ├── Auth/                    JWT, đọc claim, bộ lọc [TerminalActive]
│   ├── BackgroundJobs/          Dọn ghế hết hạn giữ (30 giây/lần)
│   ├── Controllers/             Các endpoint REST
│   ├── Data/                    AppDbContext, SeedData (dữ liệu mẫu)
│   ├── Entities/                Bảng dữ liệu
│   ├── Migrations/              Migration EF Core
│   ├── Services/                Nghiệp vụ: giữ ghế, giá, thanh toán, ưu đãi, báo cáo
│   └── CinemaPOS.Api.http       Request mẫu để test API trong Rider / VS
├── CinemaPOS.Desktop/
│   ├── Services/                ApiClient, SessionStore, cấu hình máy POS
│   ├── ViewModels/              Logic màn hình (MVVM)
│   ├── Views/                   Giao diện XAML
│   └── appsettings.json         Địa chỉ API + mã máy POS
└── CinemaPOS.Tests/             Unit test (xUnit)
```

## 3. Cài đặt và chạy

### 3.1. Yêu cầu

- Windows 10/11 (WPF chỉ chạy trên Windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- SQL Server 2022 Express hoặc Developer + SQL Server Management Studio
- Rider hoặc Visual Studio 2026 (tùy chọn)
- Công cụ migration: `dotnet tool install --global dotnet-ef --version 10.*`

### 3.2. Cấu hình

**Chuỗi kết nối database** — `CinemaPOS.Api/appsettings.json`, sửa `Server=` đúng tên SQL Server trên máy bạn (xem trong SSMS):

```json
"ConnectionStrings": {
  "Default": "Server=localhost\\SQLEXPRESS;Database=CinemaDb;Trusted_Connection=True;TrustServerCertificate=True"
}
```

Khóa JWT không còn nằm trong `appsettings.json`. Khi chạy máy cá nhân (Development) dùng khóa ở `appsettings.Development.json`; khi triển khai đặt biến môi trường `Jwt__Key` (tối thiểu 32 ký tự), thiếu khóa thì API dừng ngay lúc khởi động. Đổi khóa làm token cũ hết hiệu lực nên mọi người phải đăng nhập lại.

Cũng trong file này có thể chỉnh: hạn mức tự duyệt hoàn tiền (`Pos:RefundApprovalThreshold`, mặc định 200.000 đ), thời gian giữ ghế (`Pos:HoldMinutes`), giờ ngừng bán sau khi chiếu (`Pos:StopSellingMinutesAfterStart`), phụ thu định dạng phim (`Pos:FormatSurcharge`).

**Máy POS** — `CinemaPOS.Desktop/appsettings.json`:

```json
{
  "Api": { "BaseUrl": "http://localhost:5298/" },
  "Pos": { "TerminalCode": "POS-01" }
}
```

### 3.3. Chạy

**Cổng Web/Kiosk** chạy cùng API tại [localhost:5298/khach](http://localhost:5298/khach).
Mở đường dẫn này trên trình duyệt hoặc ở chế độ toàn màn hình của máy kiosk.
Khách có thể xem danh sách phim, chi tiết và lịch chiếu theo ngày (giờ Việt Nam),
tạo phiên khách hoặc đăng nhập. Phiên hết hạn sau 15 phút, hoặc khách có thể kết thúc
phiên ngay trên thanh điều hướng.

Trong môi trường Development, đăng nhập thử bằng mã `TV0001` và mật khẩu
`CinemaDemo26!` nếu cơ sở dữ liệu có thành viên mẫu. Khi triển khai, cấu hình
`CustomerPortal__PasswordHashes__<MÃ_THÀNH_VIÊN>` bằng hash BCrypt của mật khẩu
cho từng mã thành viên hiện có. Lịch chiếu chỉ hiển thị các rạp vận hành.

Từ một suất chưa bắt đầu, chọn **Chọn ghế** sau khi tạo phiên khách hoặc đăng nhập.
Trên sơ đồ, bấm ghế trống để giữ ngay, bấm lại ghế của mình để trả. Sơ đồ tự cập nhật mỗi 3 giây khi đang mở.
Ghế online được giữ mặc định 5 phút (`CustomerPortal__HoldMinutes`, từ 1 đến 15 phút),
tối đa đến khi phiên hết hạn hoặc suất bắt đầu. Khách có thể bỏ giữ từng ghế hoặc
kết thúc phiên để trả toàn bộ ghế. Web và POS dùng chung trạng thái và lượt giữ,
nên khi chọn trùng ghế, chỉ yêu cầu giữ thành công đầu tiên nhận ghế.

Sau khi giữ ghế, mở **Xem giỏ hàng**, thêm combo nếu cần và xác nhận **Demo Payment**.
Cổng áp dụng giá vé Adult hoặc Couple và kiểm tra lại lượt giữ, giá, tồn kho trước khi
phát hành vé. Đơn Paid hiển thị BookingCode và QR tải xuống được để tra cứu, nhận
vé và combo tại quầy. Trang xác nhận mở lại được trong cùng phiên khách.

**Trợ lý đặt vé (AI-01–04)**

Tại `/khach`, chọn **Trợ lý đặt vé** để bắt đầu phiên khách hoặc đăng nhập thành viên trước khi chat.
Đặt biến môi trường `GEMINI_API_KEY` hoặc `BookingChat__ApiKey` cho tiến trình **CinemaPOS.Api** và khởi động lại API.
Có thể chọn model hỗ trợ function calling bằng `BookingChat__Model` và đổi thời gian giữ mặc định 7 phút bằng `BookingChat__HoldMinutes`.
Nếu Gemini chưa được cấu hình hoặc gián đoạn, khách vẫn đặt vé được qua danh sách phim.

Ví dụ: hỏi “Ngày mai có suất nào sau 19 giờ?”, chọn mã suất để xem giá, yêu cầu giữ hai vé Adult,
chọn combo từ gợi ý rồi yêu cầu lập đơn nháp. Mở **Xem đơn và xác nhận** để kiểm tra ghế, combo và tổng tiền.
Nút **Xác nhận Demo Payment** phát hành mã đặt chỗ và QR dùng tại BOX/CON. Chatbot không có công cụ thu tiền.

Quản lý rạp dùng tab **Phim** để thêm hoặc cập nhật phim trong danh mục dùng chung.
Thể loại xuất hiện trên danh sách và trang chi tiết, mô tả xuất hiện trên trang
chi tiết. Trong tab **Suất chiếu**, chọn **Sửa suất đang chọn** để đổi phim, phòng,
ngày hoặc giờ của suất chưa bắt đầu, chưa bán vé và không còn ghế đang giữ.
Khi lưu suất, hệ thống kiểm tra khoảng cách 15 phút giữa các suất trong cùng phòng.

Quản lý rạp đăng ký máy tại tab **Máy POS**, sau đó dùng mã máy đó trong cấu hình
WPF của quầy. Tab **Quyền POS** cấp quyền cho một nhân viên hoặc nhóm làm cùng ca
trong khung giờ cụ thể (giờ Việt Nam), kể cả ca qua đêm. Có thể thu hồi từng quyền
hoặc cả nhóm đã cấp theo ca. Nếu nhân viên còn một quyền khác đang hiệu lực trên
máy, họ vẫn dùng được máy. Giao dịch mới và heartbeat kiểm tra lại quyền đã cấp.

Database được **tạo và nạp dữ liệu mẫu tự động** khi API khởi động lần đầu (`SeedData.InitializeAsync` gọi `Migrate()`), không cần chạy `dotnet ef database update`.

```powershell
# Cửa sổ 1 — API (để chạy suốt)
cd CinemaPOS.Api
dotnet run --launch-profile http

# Cửa sổ 2 — app Desktop
cd CinemaPOS.Desktop
dotnet run
```

Trong Rider: tạo cấu hình **Compound** gồm `CinemaPOS.Api: http` và `CinemaPOS.Desktop` để chạy cả hai bằng một nút. Lần đầu nếu app báo không kết nối được API, bấm **Tải lại** sau khi API đã chạy xong.

### 3.4. Chạy nhiều máy POS cùng lúc

Mở thêm cửa sổ app với mã máy khác (tham số dòng lệnh ghi đè `appsettings.json`):

```powershell
dotnet run --project CinemaPOS.Desktop -- --Pos:TerminalCode=POS-02
```

### 3.5. Làm lại database từ đầu

```powershell
cd CinemaPOS.Api
dotnet ef database drop -f
dotnet run --launch-profile http     # tự tạo lại và seed
```

## 4. Dữ liệu demo

### Tài khoản (mật khẩu đều là `123456`)

| Mã | Vai trò | Rạp / khu vực | Ghi chú |
| --- | --- | --- | --- |
| NV01 | Nhân viên | HN01 | Được cấp quyền POS-01, POS-02, POS-03 |
| NV02 | Nhân viên | HN01 | Chỉ được cấp POS-02 (đăng nhập POS-01 sẽ bị từ chối) |
| NV03 | Nhân viên | HN02 | Khác rạp với POS-01 → bị từ chối (TC-01) |
| QLR01 | Quản lý rạp | HN01 | |
| QLR02, QLR03 | Quản lý rạp | HN02, HN03 | Rạp demo |
| QLKV01 | Quản lý khu vực | Khu vực Hà Nội | Chỉ xem |

### Rạp và máy POS

| Rạp | Ghi chú |
| --- | --- |
| HN01 Bỏng Ngô Hà Đông | Rạp chạy POS thật: 4 phòng × 96 ghế (hàng E–G VIP, hàng H ghế đôi), suất chiếu 7 ngày, bắp nước có tồn kho |
| HN02, HN03 | **DỮ LIỆU DEMO**: chỉ có phòng, trưởng rạp và doanh thu mẫu 14 ngày (mã đơn `DEMO-…`) |

Máy POS của HN01: `POS-01`, `POS-02` hoạt động; `POS-03` **bị khóa sẵn** để test.

### Bảng giá vé (ngày thường, 2D)

| Loại vé | Ghế thường | Ghế VIP | Ghế đôi |
| --- | --- | --- | --- |
| Adult | 75.000 | 85.000 | – |
| U22 | 55.000 | 65.000 | – |
| Children | 45.000 | 55.000 | – |
| Couple | – | – | 160.000 / cặp |
| Couple U22 | – | – | 120.000 / cặp |

Cuối tuần +15.000/ghế; 3D +20.000/ghế; IMAX +40.000/ghế.

### Mã ưu đãi, thành viên, Gift Card

| Mã | Loại | Nội dung | Dùng để test |
| --- | --- | --- | --- |
| `KM20VE` | Coupon | Giảm 20% tiền vé, tối đa 60.000 | Giảm theo % |
| `BAPFREE` | Coupon | Tặng 1 Bắp ngọt M | Cần có Bắp ngọt M trong giỏ |
| `VCADULT01` | Voucher | Đổi 1 vé Adult (1 lượt) | Dùng lần 2 bị từ chối |
| `VC50K` | Voucher | Giảm 50.000 cho đơn từ 150.000 (1 lượt) | Điều kiện đơn tối thiểu |
| `KMHETHAN` | Coupon | Đã hết hạn | TC-08 |
| `VCDADUNG` | Voucher | Đã dùng hết lượt | TC-08 |
| `PP-NV01` | PP-Card | Giảm 15% bắp nước, chỉ NV01, tối đa 2 lần/ngày | Nhân viên khác dùng bị từ chối |

| Gift Card | Số dư |
| --- | --- |
| `GC500K` | 500.000 |
| `GC100K` | 100.000 (dùng để test Gift Card + tiền mặt, TC-07) |
| `GCHETHAN` | Đã hết hạn |

Thành viên: `TV0001` Nguyễn Văn An — 0912345678; `TV0002` Trần Thị Bình — 0987654321.

## 5. Chức năng đã làm

### MVP bắt buộc — hoàn thành

| Mã spec | Chức năng |
| --- | --- |
| 2.1–2.3, BR-01 | Đăng nhập 3 vai trò bằng JWT; nhân viên chỉ đăng nhập được tại máy POS của rạp mình, máy không bị khóa và còn hạn cấp quyền |
| POS-01 | Xem suất theo phim / giờ / phòng (cùng một nguồn dữ liệu) |
| POS-02 | Sơ đồ ghế: Trống / Máy này giữ / Máy khác giữ / Đã bán / Khóa; tự cập nhật 5 giây |
| POS-03, POS-04, BR-03, BR-04 | 5 loại vé, giá theo loại ghế + ngày + định dạng; vé đôi luôn đủ cặp; U22/Children phải xác nhận kiểm tra giấy tờ |
| POS-05 | Chọn nhanh N ghế liền nhau ở hàng giữa |
| POS-06, BR-02 | Giữ ghế 5 phút, chống 2 máy giữ cùng ghế bằng UNIQUE index; tự giải phóng khi hết hạn |
| POS-07 → POS-11 | Giỏ hàng chung BOX/CON: Select (+/−), Change, Delete, Delete All |
| POS-12 → POS-14 | Bắp nước, combo (tồn kho tính theo thành phần), tìm kiếm, lọc danh mục |
| POS-16 → POS-18, BR-06, BR-13 | Thanh toán Cash (tiền thừa), QR/Credit mô phỏng; chốt đơn trong 1 transaction; chống thu 2 lần bằng IdempotencyKey |
| MGR-01 | Dashboard theo ngày nghiệp vụ của rạp, gồm số tiền hoàn, số giao dịch hoàn đã duyệt, lượt in lại và lượt mở két thủ công. |
| MGR-02 | Tab Nhân viên quản lý hồ sơ bán hàng, mật khẩu, trạng thái tài khoản và xem ca/máy được phân. Phân ca tại tab Quyền POS. |
| MGR-04, BR-04 | Danh mục F&B quản lý sản phẩm, giá, tồn và ẩn/hiện theo rạp. Bảng giá vé đặt giá cơ bản theo loại vé, ghế và ngày. |
| MGR-03 | Tạo / xóa suất chiếu, chặn trùng giờ trong phòng (+15 phút vệ sinh) |
| MGR-05, TC-13 | Danh sách máy POS (Online/Offline/Locked), khóa / mở khóa từ xa |
| MGR-06, BR-12 | Điều khiển máy POS từ xa: đăng xuất phiên, bật/tắt nhận đơn mới, gửi thông báo; mọi lệnh ghi `PosCommands` và `AuditLogs` |
| 3.5 Timeline | Phím **Timeline · Suất sắp chiếu** trên BOX: các suất gần nhất kèm thời gian còn lại và số ghế trống; chọn suất chỉ mở sơ đồ ghế, không đổi giỏ hàng |
| REG-01 → REG-04, BR-14 | Danh sách rạp, trưởng rạp, biểu đồ so sánh doanh thu và số liệu ngoại lệ theo từng rạp và tổng khu vực trong khoảng ngày đã chọn. |

### MVP mở rộng — đang làm

| Mã spec | Chức năng | Trạng thái |
| --- | --- | --- |
| 3.5 Member, 3.7 Quick Membership | Tra cứu thành viên, tạo nhanh, tích điểm 1 điểm / 10.000 đ sau khi Paid | Đã làm |
| 3.5 Coupon / Voucher / PP-Card, BR-07 | Áp mã có kiểm tra hiệu lực, lượt, điều kiện; tối đa 1 mã / đơn; giảm giá phân bổ theo dòng | Đã làm |
| 3.6 Gift Card, POS-16, BR-08 | Gift Card + Cash / QR / Credit cho phần còn lại; không trừ vượt số dư | Đã làm |
| 3.5 Ticket, 9.2, BR-09, BR-10 | Lấy vé online đã thanh toán ở BOX, giao bắp nước ở CON | Đã làm |
| 3.5 QR | Quét QR xem thông tin vé và trạng thái nhận | Đã làm |
| 3.7 Reprint | In lại vé có dấu REPRINT + nhật ký | Đã làm |

### Nâng cao — chưa làm

Nhật ký AuditLogs đầy đủ (BR-12), thống kê khu vực chi tiết.

## 6. Các điểm thiết kế quan trọng

**Chống bán trùng ghế (BR-02, TC-04).** Hai lớp bảo vệ ở database:
`SeatHolds` có UNIQUE `(ShowtimeId, SeatId)` → 2 máy không giữ cùng ghế cùng lúc;
`TicketSeats` có UNIQUE `(ShowtimeId, SeatId) WHERE IsActive = 1` → mỗi ghế chỉ có 1 vé còn hiệu lực.
Dù hai yêu cầu đến cùng một mili-giây, database vẫn chỉ nhận một.

**Giá luôn tính ở API.** App chỉ gửi loại vé, mã ghế, mã sản phẩm, số lượng và mã ưu đãi. Khi thanh toán, API tính lại giá từ bảng `TicketPrices` / `Products`, kiểm tra lại ghế còn giữ, tồn kho, mã ưu đãi rồi mới ghi đơn.

**Chốt đơn trong 1 transaction (POS-17).** Trừ Gift Card → trừ lượt mã → trừ tồn kho → bỏ giữ ghế → lưu đơn, vé, thanh toán → cộng điểm. Một bước lỗi thì hủy toàn bộ. Trừ tồn kho / số dư / lượt mã dùng `UPDATE … WHERE còn đủ`, nên hai máy tranh món cuối cùng chỉ một máy thành công.

**Chống thu tiền 2 lần (POS-18, BR-13).** Mỗi lần mở hộp thoại thanh toán, app tạo một `IdempotencyKey`. `Orders.IdempotencyKey` là UNIQUE. Mất mạng giữa chừng thì app tra `GET /api/orders/by-key/{key}` trước khi thử lại với cùng key.

**Ngày nghiệp vụ.** Tính từ **06:00 đến 05:59 sáng hôm sau** (giờ Việt Nam). Đơn bán lúc 00:30 ngày 30/11 thuộc ngày nghiệp vụ 29/11. Database lưu giờ UTC, chỉ đổi sang giờ Việt Nam khi hiển thị.

**Doanh thu (mục 6.3 spec).** Chỉ tính đơn đã thanh toán. Doanh thu vé / F&B đã trừ phần giảm giá phân bổ cho từng dòng, nên `Vé + F&B = Thuần`. Dashboard rạp và báo cáo khu vực dùng chung `ReportService`, nên số liệu luôn khớp (TC-14).

**Khóa máy POS (TC-13).** API chặn ngay mọi giao dịch mới từ máy bị khóa (HTTP 423, bộ lọc `[TerminalActive]`). Máy POS gửi heartbeat 10 giây/lần nên nhận lệnh khóa, trả ghế đang giữ và tự đăng xuất.

## 7. Danh sách API

Tất cả cần header `Authorization: Bearer <token>` trừ đăng nhập. File `CinemaPOS.Api/CinemaPOS.Api.http` có request mẫu.

| Phương thức | Đường dẫn | Vai trò | Mục đích |
| --- | --- | --- | --- |
| POST | `/api/auth/login` | Tất cả | Đăng nhập, nhận JWT |
| POST | `/api/auth/logout` | Tất cả | Đăng xuất, máy POS về Offline |
| GET | `/api/auth/me` | Tất cả | Xem claim trong token |
| GET | `/api/showtimes?date=` | Staff, QLR | Suất chiếu theo ngày |
| GET | `/api/showtimes/{id}/seats?cartId=` | Staff, QLR | Sơ đồ ghế |
| GET | `/api/showtimes/{id}/prices` | Staff, QLR | Bảng giá của suất |
| POST | `/api/holds` | Staff | Giữ ghế |
| POST | `/api/holds/release` | Staff | Bỏ giữ một số ghế |
| POST | `/api/holds/release-cart` | Staff | Bỏ giữ cả giỏ |
| GET | `/api/movies` | Tất cả | Danh sách phim |
| GET | `/api/products` | Staff, QLR | Bắp nước + số lượng còn bán |
| GET | `/api/members/search?q=` | Staff, QLR | Tra cứu thành viên |
| POST | `/api/members/quick` | Staff | Quick Membership |
| POST | `/api/benefits/preview` | Staff | Xem trước tiền giảm của mã |
| GET | `/api/giftcards/{code}` | Staff | Số dư Gift Card |
| POST | `/api/orders/checkout` | Staff | Thanh toán, phát hành vé |
| GET | `/api/orders/by-key/{key}` | Staff | Tra đơn theo IdempotencyKey |
| GET | `/api/pickup/lookup?code=` | Staff | Tra mã booking, mã đơn hoặc QR vé trong rạp |
| POST | `/api/pickup/{bookingCode}/tickets` | Staff | Xác nhận nhận vé online một lần |
| POST | `/api/pickup/{bookingCode}/products` | Staff | Giao F&B và trừ tồn thành phần một lần |
| POST | `/api/pickup/{orderCode}/reprint` | Staff | Cấp phép và ghi nhật ký một lần in lại |
| POST | `/api/terminals/heartbeat` | Staff | Máy POS báo trạng thái |
| GET | `/api/manage/dashboard?date=` | QLR | Dashboard rạp |
| GET | `/api/manage/terminals` | QLR | Danh sách máy POS |
| POST | `/api/manage/terminals/{id}/lock` · `/unlock` | QLR | Khóa / mở khóa máy |
| GET | `/api/manage/rooms` | QLR | Phòng chiếu |
| GET / POST | `/api/manage/showtimes` | QLR | Xem / tạo suất chiếu |
| DELETE | `/api/manage/showtimes/{id}` | QLR | Xóa suất chưa bán vé |
| GET | `/api/region/overview?from=&to=` | QLKV | Báo cáo khu vực |

## 8. Kiểm thử nghiệm thu

Ở môi trường Development, API tạo một đơn online mẫu tại HN01 gồm một vé và một Combo Solo đã thanh toán. Dùng `ONLINE-HN01-01` để nhận tại quầy. Máy quét QR dạng bàn phím có thể nhập mã và gửi Enter. Vé in mang QR chứa chính mã vé. Giao vé và giao bắp nước là hai lần xác nhận độc lập, dùng chung đơn gốc. Trạng thái nhận được giữ qua các lần khởi động lại.

Hộp thoại máy in Windows chỉ gửi yêu cầu nhận vé hoặc Reprint sau khi nhân viên chọn in. API ghi nhận lần cấp phép trước khi gửi bản in cho Windows. Nếu máy in lỗi sau bước đó, tra lại đơn và dùng Reprint để xuất bản có dấu.

| Mã | Kịch bản | Cách thử nhanh |
| --- | --- | --- |
| TC-01 | Sai rạp / máy khóa | NV03 đăng nhập POS-01; NV01 đăng nhập POS-03 |
| TC-02 | Xem theo phim / giờ / phòng | Đổi 3 nút chế độ xem: cùng số suất |
| TC-03 | Adult + U22 + Couple | Chọn 3 loại vé, kiểm tra giá và ghế |
| TC-04 | Hai máy giữ một ghế | Mở 2 app (POS-01, POS-02), cùng bấm 1 ghế |
| TC-05 | Select / Change / Delete / Delete All | Các nút trong giỏ |
| TC-06 | Vé + combo | 2 vé + Combo Couple, kiểm tra tồn kho giảm |
| TC-07 | Gift Card + Cash | Đơn > 100.000, dùng `GC100K`, phần còn lại trả tiền mặt |
| TC-08 | Mã hết hạn / hết lượt | Nhập `KMHETHAN`, `VCDADUNG`: hiện lý do |
| TC-13 | Khóa máy POS | QLR01 khóa POS-01 khi NV01 đang bán |
| MGR-06 | Điều khiển từ xa | QLR01 tab **Máy POS**: chọn POS-01 → **Bật/Tắt nhận đơn** (POS-01 hiện dải vàng, giữ ghế/thanh toán bị chặn, lấy vé online vẫn được); nhập nội dung → **Gửi thông báo** (hiện trên POS-01 trong ~10 giây); **Đăng xuất từ xa** (POS-01 trả ghế và về màn hình đăng nhập, NV01 đăng nhập lại được) |
| 3.5 Timeline | Phím Timeline | NV01 bấm **Timeline · Suất sắp chiếu**, chọn một suất → sơ đồ ghế mở đúng suất, giỏ hàng giữ nguyên |
| TC-14 | Tổng khu vực | QLKV01: tổng = cộng 3 rạp |
| TC-09 | Nhận vé online | BOX → Lấy vé online → `ONLINE-HN01-01` → in. Tra lại thấy vé đã nhận. |
| TC-10 | Đổi bắp nước | CON → Đổi bắp nước → cùng mã → xác nhận giao. Lần hai hiển thị đã nhận. |
| TC-11 | Refund có duyệt | Tại quầy chọn **Yêu cầu hoàn**, tra đơn và nhập lý do. Quản lý cùng rạp mở **Duyệt hoàn tiền** để duyệt hoặc từ chối. Khi duyệt, hệ thống hoàn toàn bộ số thực thu, đảo điểm đã cộng và ghi giảm doanh thu vào ngày nghiệp vụ duyệt. |
| TC-12 | Reprint và mở két | Tra QR `TKT-HN01-01`, mở Reprint sau khi nhận vé, kiểm tra dấu REPRINT trên bản in và người/máy/giờ trong AuditLogs. Chọn **Mở két**, nhập lý do và kiểm tra bản ghi ManualCashDrawerOpen trong AuditLogs. |

## 9. Quy ước phát triển

### AI Analyst trên dashboard rạp và khu vực

API dùng cấu hình Gemini của chatbot. Migration `AnalystViews` tạo bốn view, bảng `AiQueryLogs` và database role `CinemaAnalystReader` chỉ có SELECT trên bốn view. Sau khi API chạy migration, DBA ánh xạ **một login SQL Server riêng, không có server role quản trị** vào database nghiệp vụ, ví dụ với login đã cấp tên `CinemaAnalyticsLogin`:

```sql
CREATE USER CinemaAiReader FOR LOGIN CinemaAnalyticsLogin;
ALTER ROLE CinemaAnalystReader ADD MEMBER CinemaAiReader;
```

Đặt biến môi trường backend `ConnectionStrings__AnalyticsReadOnly` trỏ **cùng server và database** với kết nối nghiệp vụ, dùng thông tin đăng nhập của login này. Ví dụ cấu trúc: `Server=...;Database=...;User ID=CinemaAnalyticsLogin;Password=...;Encrypt=True`. Lưu mật khẩu trong cấu hình riêng của môi trường. Khởi động lại API rồi mở **Trợ lý AI phân tích** trên dashboard. Ví dụ: “Top 3 sản phẩm bán nhiều nhất tháng này”. SQL hiển thị kèm giá trị tham số. Khoản hoàn lấy theo ngày phê duyệt. Số lần mở két thủ công được tính từ nhật ký theo nhân viên, rạp và ngày nghiệp vụ.

- **Thêm / sửa bảng:** sửa `Entities/` + `AppDbContext`, rồi
  `cd CinemaPOS.Api && dotnet ef migrations add TenMoTa`. Không sửa migration đã có.
- **Thêm dữ liệu mẫu:** viết hàm `Seed…Async` trong `Data/SeedData.cs`, gọi trong `InitializeAsync` với điều kiện "bảng còn trống".
- **Tiền:** luôn dùng `decimal`, cột `HasPrecision(18, 0)`.
- **Thời gian:** lưu UTC trong database, đổi sang giờ Việt Nam (`SeedData.VnOffset`) khi trả về.
- **API trả lỗi nghiệp vụ** dạng `{ "message": "..." }` (`ApiError`): 401 hết phiên, 403 không có quyền, 409 xung đột (ghế, tồn kho), 422 mã ưu đãi không áp dụng được, 423 máy bị khóa.
- **Git:** không commit `bin/`, `obj/`, `.idea/`, `.vs/` (đã có `.gitignore`). Làm tính năng mới trên nhánh riêng `feat/...`, tạo Pull Request vào `main`.

### Tầng AI dùng chung (AI Orchestration — SRS v3 mục 6.3)

Mọi lời gọi LLM đi qua `Services/LlmGateway.cs`, nên đổi nhà cung cấp (Gemini, OpenAI, LLM cục bộ) chỉ cần sửa một lớp.
Khóa API vẫn đọc theo thứ tự `Ai__ApiKey`, `BookingChat__ApiKey`, `GEMINI_API_KEY`. Model chọn theo từng tính năng:
`Ai__Chat__Model`, `Ai__Review__Model`, `Ai__Analyst__Model`; để trống thì dùng `Ai__Model` rồi `BookingChat__Model`.
Khi nhà cung cấp trả 429/5xx, gateway thử lại một lần (`Ai:MaxAttempts`, `Ai:RetryDelayMs`) và ghi log số token mỗi lần gọi.

- **Chatbot đặt vé:** prompt nhận trạng thái ghế đang giữ do Backend tính, nên LLM lập đơn nháp đúng mã suất.
  Công cụ `clarify` cho LLM soạn câu hỏi lại, nhưng câu hỏi có chữ số hoặc tiền tệ bị thay bằng câu mặc định (BR-15).
  Gợi ý combo xét số khách, vé đôi, phim gia đình (nhãn P/K, hoạt hình) và suất khuya.
- **Review:** prompt kiểm duyệt gửi kèm tên, thể loại và phần giới thiệu phim để phân biệt spoiler với nội dung đã công khai.
  `PendingReviewModerationJob` cứ `Ai:Review:RetryMinutes` phút duyệt lại các đánh giá còn `PendingModeration` (BR-17).
- **Text-to-SQL:** plan dùng structured output có `chart` (bar/line/pie/none); Backend kiểm tra gợi ý theo dữ liệu thật.
  Sau khi chạy SQL, LLM diễn giải kết quả (tắt bằng `Ai:Analyst:Explain=false`). Câu diễn giải có con số không nằm trong
  bảng kết quả sẽ bị bỏ, giữ câu trả lời dựng sẵn. Panel Desktop có câu hỏi mẫu, biểu đồ đường và tỷ trọng %.

### Tài khoản thành viên trên Cổng khách

Tại `/khach` → **Đăng nhập**, khách đăng nhập bằng mã thành viên hoặc số điện thoại. Khách mới đăng ký bằng họ tên, số điện thoại
và mật khẩu (ít nhất 8 ký tự), hệ thống cấp mã `TVxxxx`. Thẻ tạo nhanh tại quầy chưa có mật khẩu: nhập số điện thoại cùng mã in
trên thẻ để kích hoạt. Mật khẩu lưu dạng BCrypt trong `Members.PasswordHash` (migration `MemberAccountsAndAiLogs`).
Cấu hình cũ `CustomerPortal:PasswordHashes:{mã}` vẫn dùng được.

Môi trường Development nạp thêm dữ liệu demo đánh giá (`Data/DemoReviews.cs`): một suất *Biệt Đội Ngân Hà* đã chiếu xong tại HN01,
vé đã thanh toán cho TV0001, TV0002 và TV9001–TV9006. Mật khẩu Cổng khách của các tài khoản này là `CinemaDemo26!`.
TV9001–TV9006 có sẵn 6 đánh giá chờ duyệt, trong đó có 1 spoiler và 1 spam. Khi API có khóa Gemini, job kiểm duyệt chạy khoảng
10 giây sau khi khởi động, gắn cờ và tạo bản tóm tắt (TC-17, TC-18). TV0001, TV0002 chưa đánh giá, dùng để gửi đánh giá trực tiếp khi demo.

### Chatbot nhiều bước và Text-to-SQL có điều kiện lọc

Một tin nhắn có thể chạy tối đa `BookingChat:MaxSteps` (mặc định 4) công cụ nối tiếp, ví dụ “Đặt 2 vé Adult phim Biệt Đội Ngân Hà
suất tối nay” sẽ tìm suất rồi giữ ghế. Chỉ công cụ chỉ đọc (tìm suất, xem ghế/giá, `get_movie_info`) được nối tiếp. Giữ ghế,
lập đơn, hủy giữ và hỏi lại luôn kết thúc lượt. `get_movie_info` trả nội dung phim, điểm và tóm tắt đánh giá đã cache để tư vấn phim.
Các tool đã gọi kèm tham số được lưu ở `ChatMessages.ToolCallsJson`.

AI Analyst chấp nhận `WHERE cột toán_tử giá_trị [AND …]` (tối đa 5 điều kiện, có `LIKE`). Giá trị luôn đi qua tham số `@w0…`.
Không lọc được RegionId, CinemaId, CinemaName, BusinessDate: phạm vi do Backend gắn. Cột ảo `StartHour` (giờ bắt đầu suất, 0–23)
dùng để hỏi theo khung giờ. Khi kết quả có đúng hai kỳ theo tháng hoặc ngày, Backend tự tính chênh lệch và %.
`AiQueryLogs.Reason` ghi lý do từ chối hoặc lỗi.

### Điều khiển máy POS từ xa (MGR-06) và phím Timeline

API mới cho quản lý rạp (chỉ máy thuộc rạp của mình):

| Phương thức | Đường dẫn | Mục đích |
| --- | --- | --- |
| POST | `/api/manage/terminals/{id}/logout` | Đăng xuất từ xa: phiên đăng nhập trước thời điểm này nhận 423, máy trả ghế và về màn hình đăng nhập |
| POST | `/api/manage/terminals/{id}/orders` | `{ "accepting": false/true }` tạm ngưng/mở lại nhận đơn mới; khi ngưng, giữ ghế và thanh toán trả 409 |
| POST | `/api/manage/terminals/{id}/notify` | `{ "message": "..." }` gửi thông báo (≤ 300 ký tự), máy nhận một lần qua heartbeat |
| GET | `/api/showtimes/upcoming?count=12` | Phím Timeline: suất còn bán được gần nhất, kèm số ghế trống (nhân viên và quản lý rạp) |

Token đăng nhập mang claim `loginAt`; `PosTerminals.SessionsRevokedAtUtc` lưu mốc thu hồi phiên. Heartbeat trả thêm
`AcceptingOrders` và danh sách `Notices`. Migration `RemoteTerminalControl` thêm các cột tương ứng.

### Đợt sửa theo review SRS v3 (03/12/2026)

- **Bán Gift Card ở quầy**: nút "Bán Gift Card" trên thanh trạng thái (`POST /api/giftcards/sell`, mệnh giá 50.000–5.000.000 đ, bội số 10.000 đ). Tiền bán thẻ ghi vào bảng `GiftCardSales`, không tạo Order nên không cộng vào doanh thu vé/F&B; dashboard rạp hiện riêng ô Gift Card. Bấm lại cùng khóa chống trùng chỉ phát hành 1 thẻ.
- **Hoàn tiền theo hạn mức**: yêu cầu hoàn ≤ `Pos:RefundApprovalThreshold` được duyệt ngay tại quầy (ghi `RefundAutoApproved`), lớn hơn thì chờ quản lý.
- **Chatbot**: trả lời dạng stream (NDJSON, file `wwwroot/customer/chat.js`), hiện từng bước đang làm; trình duyệt tắt JS vẫn dùng form cũ. Giới hạn 20 tin/phút theo IP và ngân sách gọi LLM `BookingChat:LlmCallsPerMinute` (mặc định 40); hết ngân sách thì bot báo bận thay vì gọi Gemini. Phiên chat lưu ở bảng `ChatSessions` (số tin, số lần gọi LLM).
- **Kiểm duyệt đánh giá chạy nền**: gửi đánh giá xong khách thấy ngay "AI đang kiểm duyệt", hàng đợi `ReviewModerationQueue` xử lý; job quét lại bài còn chờ mỗi `Ai:Review:RetryMinutes`. Tóm tắt đánh giá chuyển sang bảng `MovieReviewSummaries`. Nội dung spoiler không có trong HTML cho tới khi khách bấm "Xem nội dung".
- **AI Analyst**: hai view doanh thu và bán F&B có thêm cột `Channel` (POS, WEB, ONLINE_CHATBOT). Giới hạn thời gian `Ai:Analyst:PlanSeconds`, `ExplainSeconds`, `TotalSeconds`; hết giờ thì bỏ phần giải thích, vẫn trả bảng số liệu. Câu hỏi tỷ trọng hiện biểu đồ tròn.
- **Quản lý khu vực**: bảng "Đánh giá phim theo rạp" (`GET /api/region/reviews`).
- Migration `SpecV3DataModel` tạo 3 bảng mới, chuyển dữ liệu tóm tắt cũ và lịch sử chat sang, rồi cập nhật 2 view. Chạy `dotnet ef database update --project CinemaPOS.Api` trước khi mở app.
- Kiểm thử: `PosCoreTests` phủ giữ ghế, vé + combo, vé đôi, Gift Card + tiền mặt, mã hết hạn, chống thu hai lần, hoàn tiền theo hạn mức, bán Gift Card, thống kê đánh giá.

## 10. Hạn chế và việc còn lại

- Bắp nước bỏ vào giỏ chưa giữ chỗ trong kho như ghế; tồn kho được kiểm tra lại và trừ khi thanh toán.
- Token có hạn 12 giờ; chuyển nhân viên sang rạp khác thì phiên đang mở vẫn thấy dữ liệu rạp cũ tới khi đăng nhập lại (có thể thêm `TokenVersion`).
- Quản lý rạp / khu vực đăng nhập được trên mọi máy chạy app (dữ liệu vẫn giới hạn theo tài khoản).
- Máy in, máy quét, két tiền đang mô phỏng; in vé qua máy in Windows (có thể chọn Microsoft Print to PDF).
- Chạy `dotnet test CinemaPOS.Tests` để kiểm tra lõi POS, lấy vé, đổi F&B, AI và nhật ký in lại trên SQLite. Các test cần SQL Server (view, khóa dòng) tự bỏ qua khi không có SQL Server.
- Két mô phỏng dùng quyền POS còn hiệu lực của nhân viên tại máy. Mỗi lần mở thủ công cần nhập lý do.
