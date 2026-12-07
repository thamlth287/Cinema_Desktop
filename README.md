
# CinemaHub: app khách trên desktop

`CinemaPOS.Customer` là app WPF (.NET 10) để khách tự xem phim, chọn ghế, mua vé và combo bắp nước. App chạy trên máy kiosk đặt tại rạp Bỏng Ngô hoặc trên máy tính Windows của khách. Toàn bộ dữ liệu và nghiệp vụ nằm ở `CinemaPOS.Api`; app chỉ hiển thị và gửi yêu cầu.

App khách là một phần của hệ thống Cinema POS (đặc tả `Cinema_POS_SRS_v3_AI_Integrated.docx`). Các mã như `BR-02`, `TC-04` trong tài liệu này lấy theo đặc tả đó.

> Thanh toán QR và thẻ là mô phỏng (Demo Payment), không nối với cổng thanh toán thật.

## Mục lục

1. [Chức năng](#1-chức-năng)
2. [Kiến trúc](#2-kiến-trúc)
3. [Cấu trúc thư mục](#3-cấu-trúc-thư-mục)
4. [Cài đặt và chạy](#4-cài-đặt-và-chạy)
5. [Cấu hình](#5-cấu-hình)
6. [Tài khoản và dữ liệu demo](#6-tài-khoản-và-dữ-liệu-demo)
7. [Luồng đặt vé](#7-luồng-đặt-vé)
8. [Trợ lý đặt vé AI](#8-trợ-lý-đặt-vé-ai)
9. [API dành cho app khách](#9-api-dành-cho-app-khách)
10. [Kịch bản kiểm thử](#10-kịch-bản-kiểm-thử)
11. [Các phần khác của hệ thống](#11-các-phần-khác-của-hệ-thống)
12. [Hạn chế](#12-hạn-chế)

## 1. Chức năng

| Màn hình | Khách làm được gì |
| --- | --- |
| Trang chủ | Carousel "Phim hot" (5 phim có suất gần nhất, tự chuyển 5 giây/lần), các kệ phim cuộn ngang, tab Đang chiếu / Sắp chiếu, ô tìm phim, câu hỏi nhanh cho trợ lý |
| Chi tiết phim | Thông tin phim, trailer, tóm tắt đánh giá do AI viết, đánh giá của khán giả (che spoiler, 10 bài mỗi trang), suất chiếu theo ngày gom theo rạp, viết đánh giá |
| Lịch chiếu | Suất chiếu của mọi phim trong một ngày, mỗi ô ghi giờ, phòng và số vé còn trống |
| Chọn ghế | Sơ đồ ghế của suất, bấm để giữ hoặc bỏ giữ, đổi loại vé từng ghế, đồng hồ đếm ngược thời gian giữ |
| Thanh toán | Vé đang giữ, thêm combo, nhập mã giảm giá, chọn QR hoặc thẻ (mô phỏng), xác nhận |
| Biên nhận | Mã nhận vé, QR để quét tại quầy BOX/CON, danh sách vé và hóa đơn |
| Lịch sử giao dịch | Đơn trong phiên hiện tại. Thành viên xem thông tin tài khoản và các đơn online hoặc tại quầy đã gắn với tài khoản, kèm hóa đơn từng đơn |
| Tài khoản | Bấm vào tên thành viên để xem thông tin cá nhân ở chế độ chỉ đọc. App hỗ trợ đăng ký, đăng nhập, đặt lại mật khẩu qua OTP, đổi mật khẩu và đăng xuất |
| Trợ lý AI | Khung chat bên phải: tìm suất, gợi ý ghế và combo, giữ ghế, lập đơn nháp |

Khách vãng lai xem được phim, lịch chiếu, trailer và chat với trợ lý. Chọn ghế và thanh toán cần đăng nhập thành viên: khi khách vãng lai bấm đặt vé, app mở khung đăng nhập, đăng nhập xong thì đi tiếp tới đúng màn hình đang định mở.

App chỉ có một cửa sổ. Trailer, khung tài khoản và hộp xác nhận mở thành lớp phủ trong cửa sổ đó, hợp với máy kiosk chạy toàn màn hình.

| Phím | Tác dụng |
| --- | --- |
| F11 | Bật / tắt toàn màn hình (chế độ kiosk) |
| Esc | Đóng lớp phủ đang mở |

Lỗi ngoài dự kiến không làm tắt app: app báo lỗi ở thanh thông báo rồi khách thao tác tiếp.

## 2. Kiến trúc

```text
┌──────────────────────────────┐   HTTP + cookie phiên khách   ┌────────────────────────────────┐   EF Core   ┌────────────┐
│ CinemaPOS.Customer (WPF)     │ ────────────────────────────▶ │ CinemaPOS.Api                  │ ──────────▶ │ SQL Server │
│  · Views (XAML)              │   /khach/api/app/...          │  · CustomerAppController       │             └────────────┘
│  · ViewModels (MVVM)         │   /khach/api/tro-ly/...       │  · PageModel của Cổng khách    │
│  · Services/CustomerApi.cs   │ ◀──────────────────────────── │  · SeatHoldService, LlmGateway │
└──────────────────────────────┘          JSON (DTO)           └────────────────────────────────┘
               ▲                                                            ▲
               └───────────── CinemaPOS.Shared (DTO, SeatStatus, PaymentMethods) ┘
```

Một số điểm cần biết khi sửa code:

- `CustomerAppController` không có nghiệp vụ riêng. Mỗi endpoint gọi lại PageModel mà Cổng khách web đang dùng (`CustomerPortal`, `CustomerExplore`, `CustomerSeats`, `CustomerCheckout`). Vì vậy giá vé, giữ ghế, mã giảm giá, thanh toán mô phỏng và quyền xem vé của app và web là một.
- App giữ phiên bằng cookie `Path=/khach` (cùng cookie với web). Lệnh ghi (POST) phải gửi antiforgery token trong header `RequestVerificationToken`; token lấy từ `GET /khach/api/app/phien`. `CustomerApi.cs` tự làm việc này.
- App không tự tính tiền. Trang thanh toán xin báo giá từ API, API trả `quoteToken` có chữ ký. Khi xác nhận, API kiểm tra lại ghế còn giữ, giá và tồn kho rồi mới phát hành vé.
- Giữ ghế đi qua cùng `SeatHoldService` với quầy POS, nên app khách, web và quầy không bán trùng một ghế (BR-02). Hai yêu cầu giữ cùng một ghế thì yêu cầu đến trước thắng.
- API giới hạn tần suất: 120 lệnh POST mỗi phút mỗi IP cho app, 10 lần mỗi phút cho đăng nhập / đăng ký / OTP, 20 tin nhắn mỗi phút cho trợ lý.

| Thành phần | Công nghệ |
| --- | --- |
| App khách | WPF `net10.0-windows`, CommunityToolkit.Mvvm 8.4, QRCoder 1.9 |
| Backend | ASP.NET Core (.NET 10), Razor Pages + Web API, BCrypt |
| Dữ liệu | SQL Server 2022, EF Core 10 code-first |
| AI | Gemini qua `Services/LlmGateway.cs` |

## 3. Cấu trúc thư mục

```text
CinemaPOS.Customer/
├── App.xaml(.cs)              Đọc appsettings.json, tạo CustomerApi, mở cửa sổ chính, bắt lỗi chưa xử lý
├── MainWindow.xaml(.cs)       Khung app: thanh điều hướng, vùng trang, lớp phủ, khung chat; phím F11 / Esc
├── Converters.cs              Converter cho XAML (tiền, ngày giờ, trạng thái ghế, ảnh…)
├── appsettings.json           Địa chỉ API, chế độ toàn màn hình
├── Services/
│   └── CustomerApi.cs         HttpClient có cookie, antiforgery token, gọi /khach/api/app và /khach/api/tro-ly
├── ViewModels/
│   ├── MainViewModel.cs       Điều hướng (có nút Quay lại), phiên khách, thông báo, mở trợ lý
│   ├── BrowseViewModels.cs    Trang chủ, Chi tiết phim, Lịch chiếu, Lịch sử giao dịch
│   ├── BookingViewModels.cs   Chọn ghế, Thanh toán, Biên nhận
│   ├── OverlayViewModels.cs   Trailer, Tài khoản (đăng nhập / đăng ký / quên mật khẩu), Đổi mật khẩu, Xác nhận
│   └── ChatViewModel.cs       Khung chat với trợ lý AI
└── Views/                     Mỗi màn hình một file XAML: Home, Movie, Schedule, Seats, Checkout, Receipt,
                               Tickets, Account, ChangePassword, Confirm, Trailer, ChatPanel
```

Phía backend, các file liên quan tới app khách:

```text
CinemaPOS.Api/
├── Controllers/CustomerAppController.cs    API JSON cho app khách
├── Controllers/CustomerChatController.cs   API trợ lý AI (/khach/api/tro-ly)
├── Pages/Customer*.cshtml(.cs)             PageModel của Cổng khách, app gọi lại để dùng chung nghiệp vụ
├── Services/SeatHoldService.cs             Giữ / bỏ giữ ghế, thời hạn giữ
├── Services/MemberAccountService.cs        Đăng ký, đăng nhập thành viên
├── Services/PasswordOtpService.cs          Gửi OTP quên mật khẩu (Dev hoặc Telegram)
├── Services/LlmGateway.cs                  Gọi Gemini cho trợ lý và tóm tắt đánh giá
└── BackgroundJobs/ReleaseExpiredHoldsJob.cs  Trả ghế hết hạn giữ
```

## 4. Cài đặt và chạy

### 4.1. Yêu cầu

- Windows 10/11 (WPF chỉ chạy trên Windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- SQL Server 2022 Express hoặc Developer
- Rider hoặc Visual Studio 2026 (tùy chọn)

### 4.2. Cấu hình API

Sửa `Server=` trong `CinemaPOS.Api/appsettings.json` cho đúng tên SQL Server trên máy:

```json
"ConnectionStrings": {
  "Default": "Server=localhost\\SQLEXPRESS;Database=CinemaDb;Trusted_Connection=True;TrustServerCertificate=True"
}
```

Chạy ở môi trường Development thì khóa JWT lấy từ `appsettings.Development.json`, không cần đặt gì thêm. Khi triển khai, đặt biến môi trường `Jwt__Key` (ít nhất 32 ký tự).

Lần đầu khởi động, API tự chạy migration và nạp dữ liệu mẫu (`SeedData.InitializeAsync`), không cần `dotnet ef database update`.

### 4.3. Cấu hình app khách

`CinemaPOS.Customer/appsettings.json`:

```json
{
  "Api": { "BaseUrl": "http://localhost:5298/" },
  "Kiosk": { "FullScreen": false }
}
```

Đặt `"FullScreen": true` cho máy kiosk để app mở toàn màn hình, che cả thanh tác vụ.

### 4.4. Chạy

```powershell
# Cửa sổ 1: API (để chạy suốt)
cd CinemaPOS.Api
dotnet run --launch-profile http

# Cửa sổ 2: app khách
cd CinemaPOS.Customer
dotnet run
```

Trong Rider có sẵn cấu hình Compound `CinemaEmployee` (API + app nhân viên). Muốn chạy app khách bằng một nút thì tạo thêm một Compound gồm `CinemaPOS.Api: http` và `CinemaPOS.Customer`.

Nếu app báo "Không kết nối được máy chủ CinemaHub", kiểm tra API đã chạy xong và `Api:BaseUrl` đúng cổng (mặc định `5298`).

### 4.5. Làm lại database từ đầu

```powershell
cd CinemaPOS.Api
dotnet ef database drop -f
dotnet run --launch-profile http     # tự tạo lại và nạp dữ liệu mẫu
```

## 5. Cấu hình

Đặt trong `CinemaPOS.Api/appsettings.json` hoặc biến môi trường (dấu `:` đổi thành `__`).

| Khóa | Mặc định | Ý nghĩa |
| --- | --- | --- |
| `CustomerPortal:HoldMinutes` | 5 | Số phút giữ ghế khi khách tự chọn ghế (giới hạn 1–15) |
| `BookingChat:HoldMinutes` | 7 | Số phút giữ ghế khi trợ lý AI giữ hộ (giới hạn 1–15) |
| `Ai:ApiKey` / `BookingChat:ApiKey` / `GEMINI_API_KEY` | trống | Khóa Gemini, đọc theo thứ tự này. Thiếu khóa thì trợ lý và tóm tắt đánh giá tắt, đặt vé thường vẫn chạy |
| `Ai:Chat:Model`, `Ai:Review:Model` | trống | Model cho trợ lý và kiểm duyệt đánh giá |
| `BookingChat:MaxSteps` | 4 | Số công cụ trợ lý được gọi nối tiếp trong một tin nhắn |
| `PasswordReset:Sender` | `Dev` | `Dev`: mã OTP ghi ra log API và app tự điền sẵn. `Telegram`: gửi qua Telegram Gateway, cần `PasswordReset:TelegramToken` |
| `PasswordReset:OtpMinutes` | 5 | Hạn của mã OTP |
| `PasswordReset:ResendSeconds` | 60 | Thời gian chờ trước khi gửi lại mã |
| `Pos:StopSellingMinutesAfterStart` | 15 | Số phút sau giờ chiếu thì ngừng bán vé |
| `Trailers:FfmpegPath` | `C:\ffmpeg\bin\ffmpeg.exe` | ffmpeg dùng cho job đồng bộ trailer |

Phía app khách chỉ có hai khóa trong `CinemaPOS.Customer/appsettings.json`: `Api:BaseUrl` và `Kiosk:FullScreen`.

## 6. Tài khoản và dữ liệu demo

### Thành viên (môi trường Development)

Mật khẩu chung: `CinemaDemo26!`

| Mã | Tên / ghi chú |
| --- | --- |
| `TV0001` | Nguyễn Văn An, SĐT 0912345678. Chưa viết đánh giá, dùng để thử gửi đánh giá |
| `TV0002` | Trần Thị Bình, SĐT 0987654321. Chưa viết đánh giá |
| `TV9001`–`TV9006` | Đã có 6 đánh giá chờ duyệt (một bài spoiler, một bài spam) cho phim *Biệt Đội Ngân Hà* |

Đăng nhập được bằng mã thành viên hoặc số điện thoại. Khách mới đăng ký bằng họ tên, số điện thoại và mật khẩu (ít nhất 8 ký tự), hệ thống cấp mã `TVxxxx`. Thẻ thành viên tạo nhanh tại quầy chưa có mật khẩu: khách nhập số điện thoại cùng mã in trên thẻ để kích hoạt.

### Rạp và ghế

Rạp HN01 Bỏng Ngô Hà Đông có 4 phòng, mỗi phòng 96 ghế. Hàng E–G là ghế VIP, hàng H là ghế đôi. Lịch mẫu từ 01/12/2026 đến 31/01/2027 có 2–3 suất mỗi phim mỗi ngày tại từng rạp. Khách có thể xem lịch HN02 và HN03 trong mục Lịch chiếu ở chế độ demo. Vé online chỉ bán tại HN01 trong dữ liệu mẫu.

### Bảng giá vé (ngày thường, 2D)

| Loại vé | Ghế thường | Ghế VIP | Ghế đôi |
| --- | --- | --- | --- |
| Adult | 75.000 | 85.000 | |
| U22 | 55.000 | 65.000 | |
| Children | 45.000 | 55.000 | |
| Couple | | | 160.000 / cặp |
| Couple U22 | | | 120.000 / cặp |

Cuối tuần cộng 15.000 mỗi ghế; 3D cộng 20.000; IMAX cộng 40.000.

### Mã giảm giá để thử ở trang thanh toán

| Mã | Nội dung |
| --- | --- |
| `KM20VE` | Giảm 20% tiền vé, tối đa 60.000 |
| `BAPFREE` | Tặng 1 Bắp ngọt M (giỏ phải có món này) |
| `VC50K` | Giảm 50.000 cho đơn từ 150.000, dùng một lần |
| `KMHETHAN` | Đã hết hạn, dùng để xem thông báo lỗi |
| `VCDADUNG` | Đã hết lượt |

Mỗi đơn áp tối đa một mã.

## 7. Luồng đặt vé

1. Khách chọn phim ở trang chủ hoặc Lịch chiếu, bấm vào một suất chưa bắt đầu. Nút "Đặt vé" trên thẻ phim mở trang chi tiết và cuộn thẳng tới phần lịch chiếu.
2. Nếu chưa đăng nhập, app mở khung tài khoản. Đăng nhập hoặc đăng ký xong thì sơ đồ ghế của suất đó mở ra luôn.
3. Trên sơ đồ, ghế có năm trạng thái: Trống, Bạn đang giữ, Người khác đang giữ, Đã bán, Khóa. Bấm ghế trống để giữ ngay, bấm lại để bỏ giữ. Ghế đôi giữ và bỏ theo cả cặp.
4. Hóa đơn bên cạnh sơ đồ cho đổi loại vé từng ghế: Adult, U22, Children với ghế thường và VIP; Couple, Couple U22 với ghế đôi. Tổng tiền do API tính lại sau mỗi lần đổi. Vé U22 và Children cần xuất trình giấy tờ khi vào rạp.
5. Đồng hồ "Giữ ghế còn mm:ss" đếm ngược. Hết giờ thì ghế được trả, app tải lại sơ đồ và báo khách chọn lại.
6. Bấm Tiếp tục để sang Thanh toán. Khách thêm combo (Solo, Couple, Gia đình…), nhập mã giảm giá, chọn QR hoặc thẻ. Mỗi thay đổi gửi lên API để lấy báo giá mới.
7. Bấm xác nhận Demo Payment. API kiểm tra lại lượt giữ, giá, tồn kho bắp nước và mã giảm giá trong một transaction rồi phát hành vé.
8. Biên nhận hiện mã nhận vé (BookingCode) và QR. Tại rạp, nhân viên quét QR ở quầy BOX để in vé, ở quầy CON để giao bắp nước. Mở lại biên nhận trong mục Lịch sử giao dịch.

Đăng xuất trả lại mọi ghế khách đang giữ. Nếu phiên đăng nhập hết hạn khi khách đang ở trang chọn ghế hoặc thanh toán, app quay về trang chủ.

## 8. Trợ lý đặt vé AI

Bấm nút trợ lý trên thanh điều hướng để mở khung chat. App dùng chung hội thoại, công cụ và luật an toàn với widget chat trên web; câu trả lời được stream từng phần.

Ví dụ: hỏi "Ngày mai có suất nào sau 19 giờ?", chọn suất trong thẻ gợi ý, yêu cầu "giữ 2 vé Adult", chọn combo, rồi yêu cầu lập đơn nháp. Một tin nhắn có thể chạy tối đa `BookingChat:MaxSteps` công cụ liên tiếp, nhưng giữ ghế, bỏ giữ và lập đơn luôn kết thúc lượt trả lời.

Câu trả lời có nút "ask" (gửi một câu hỏi như khách tự gõ) và nút "link". Link theo định dạng của web như `/khach/ghe/{suất}` hay `/khach/gio/{suất}?draft=...` được app đổi thành màn hình tương ứng (sơ đồ ghế, thanh toán với đơn nháp, biên nhận, chi tiết phim, trailer). Link lạ bị bỏ qua, app không mở trang ngoài.

Trợ lý không có công cụ thu tiền. Khách luôn phải tự bấm xác nhận ở trang Thanh toán. Sau khi trợ lý giữ ghế hoặc lập đơn, màn hình ghế / thanh toán / vé đang mở được tải lại để khớp dữ liệu thật.

Trên trang chọn ghế có nút nhờ trợ lý tìm 2 ghế đẹp nhất ở giữa suất đang xem.

Khi API chưa có khóa Gemini hoặc Gemini gián đoạn, khách vẫn đặt vé bình thường qua các màn hình.

## 9. API dành cho app khách

Tất cả nằm dưới `/khach/api/app`. Lệnh POST cần header `RequestVerificationToken`.

| Phương thức | Đường dẫn | Mục đích |
| --- | --- | --- |
| GET | `/phien` | Trạng thái phiên (khách / thành viên, tên) và antiforgery token |
| POST | `/phien/khach` | Bắt đầu phiên khách vãng lai |
| POST | `/phien/dang-nhap` | Đăng nhập bằng mã thành viên hoặc SĐT |
| POST | `/phien/dang-ky` | Đăng ký thành viên mới |
| POST | `/phien/quen-mat-khau/otp` | Gửi OTP 6 số tới SĐT |
| POST | `/phien/quen-mat-khau` | Đặt mật khẩu mới bằng OTP |
| POST | `/phien/doi-mat-khau` | Đổi mật khẩu |
| GET | `/phien/ho-so` | Xem thông tin cá nhân của thành viên đang đăng nhập |
| POST | `/phien/dang-xuat` | Đăng xuất, trả ghế đang giữ |
| GET | `/phim?status=&q=` | Danh sách phim đang chiếu / sắp chiếu, có tìm kiếm |
| GET | `/phim/{id}?date=` | Chi tiết phim, đánh giá, suất chiếu theo ngày |
| POST | `/phim/{id}/danh-gia` | Gửi đánh giá (AI kiểm duyệt chạy nền) |
| GET | `/lich?date=` | Lịch chiếu một ngày |
| GET | `/suat/{id}/ghe` | Sơ đồ ghế, hóa đơn tạm, hạn giữ |
| POST | `/suat/{id}/giu` | Giữ ghế |
| POST | `/suat/{id}/bo` | Bỏ giữ ghế |
| POST | `/suat/{id}/loai-ve` | Đổi loại vé của một ghế |
| POST | `/thanh-toan/bao-gia` | Báo giá (vé, combo, mã giảm, phương thức), trả `quoteToken` |
| POST | `/thanh-toan/xac-nhan` | Xác nhận Demo Payment, phát hành vé |
| GET | `/ve` | Danh sách đơn của khách |
| GET | `/ve/{orderId}?showtimeId=` | Mở lại biên nhận (chỉ chủ đơn) |
| GET | `/giao-dich` | Hồ sơ thành viên và lịch sử giao dịch mà phiên hiện tại có quyền xem |
| GET | `/giao-dich/{orderId}` | Chi tiết đơn, vé, hóa đơn và thanh toán |

Trợ lý AI: `GET /khach/api/tro-ly` (lịch sử chat), `POST /khach/api/tro-ly/moi` (cuộc trò chuyện mới), `POST /khach/api/tro-ly/tin-nhan` (gửi tin, trả NDJSON stream). Trailer: `GET /api/movies/{id}/trailer` (MP4).

Lỗi nghiệp vụ trả JSON `{ "message": "..." }`. App hiện nguyên câu này ở thanh thông báo.

## 10. Kịch bản kiểm thử

| Kịch bản | Cách thử |
| --- | --- |
| Khách vãng lai bị mời đăng nhập | Không đăng nhập, bấm một suất: khung tài khoản mở ra. Đăng nhập `TV0001` thì sơ đồ ghế mở đúng suất đó |
| Giữ và bỏ giữ ghế | Bấm ghế trống, kiểm tra đồng hồ đếm ngược; bấm lại để trả |
| Ghế đôi | Bấm một ghế hàng H: cả cặp được giữ, loại vé chỉ có Couple / Couple U22 |
| Hai nơi giữ cùng ghế (TC-04) | Mở app khách và app nhân viên (POS-01) cùng suất, cùng bấm một ghế: chỉ một bên giữ được, bên kia thấy "Người khác đang giữ" |
| Hết hạn giữ | Đặt `CustomerPortal:HoldMinutes=1`, giữ ghế rồi chờ: app báo hết giờ và tải lại sơ đồ |
| Mã giảm giá | Thử `KM20VE` (giảm đúng 20%, tối đa 60.000), `KMHETHAN` và `VCDADUNG` (hiện lý do từ chối) |
| Vé + combo | Giữ 2 ghế, thêm Combo Couple, xác nhận. Kiểm tra biên nhận có QR và đơn xuất hiện trong Lịch sử giao dịch |
| Nhận vé tại quầy | Lấy BookingCode trên biên nhận, ở app nhân viên vào BOX → Lấy vé online, nhập mã để in |
| Quên mật khẩu | Khung tài khoản → Quên mật khẩu, nhập SĐT của TV0002. Ở chế độ Dev mã OTP được điền sẵn |
| Trợ lý đặt vé | Hỏi "Đặt 2 vé Adult phim Biệt Đội Ngân Hà suất tối nay", lập đơn nháp, bấm link mở trang thanh toán |
| Đánh giá phim | Đăng nhập TV0001, gửi đánh giá cho *Biệt Đội Ngân Hà*: bài hiện trạng thái "AI đang kiểm duyệt" |
| Mất kết nối API | Tắt API khi app đang mở: app báo không kết nối được máy chủ, không bị tắt |

Unit test của backend: `dotnet test CinemaPOS.Tests`.

## 11. Các phần khác của hệ thống

| Project | Vai trò |
| --- | --- |
| `CinemaPOS.Api` | Backend cho cả app khách lẫn app nhân viên, đồng thời phục vụ Cổng khách web tại `http://localhost:5298/khach` |
| `CinemaPOS.Desktop` | App WPF cho nhân viên quầy (BOX / CON), quản lý rạp và quản lý khu vực, đăng nhập bằng JWT |
| `CinemaPOS.Shared` | DTO và hằng số dùng chung giữa API và hai app |
| `CinemaPOS.Tests` | Unit test xUnit cho lõi POS, giữ ghế, thanh toán, AI |

Tài liệu chi tiết cho app nhân viên (tài khoản NV01, QLR01, QLKV01, máy POS, danh sách API `/api/...`, kiểm thử TC-01 đến TC-14, AI Analyst) nằm trong bản README trước, xem bằng `git show 92d9fae:README.md`.

## 12. Hạn chế

- Thanh toán QR và thẻ là mô phỏng, chưa có cổng thanh toán thật.
- Bắp nước bỏ vào giỏ chưa được giữ trong kho như ghế. Tồn kho chỉ được kiểm tra và trừ lúc xác nhận thanh toán.
- Ảnh minh họa combo lấy từ link GitHub ngoài (`BookingViewModels.cs`), máy kiosk không có mạng thì không hiện ảnh.
- App chưa có chế độ tự quay về trang chủ khi kiosk bị bỏ dở; khách rời máy giữa chừng thì ghế chỉ được trả khi hết hạn giữ hoặc khi có người bấm đăng xuất.
- App chỉ chạy trên Windows.
