# CinemaPOS · CinemaHub Desktop Customer

Ứng dụng Windows cho phép khách tự đặt vé xem phim tại kiosk hoặc trên máy tính cá nhân. Khách có thể chọn suất và ghế trên giao diện, hoặc nhờ trợ lý AI tìm phim, giữ ghế và lập đơn nháp. Hai cách đặt vé dùng chung giỏ hàng và dữ liệu tại rạp.

**WPF · .NET 10 · ASP.NET Core · Entity Framework Core · SQL Server · Gemini (tùy chọn)**

> **Phạm vi mô phỏng** — Thanh toán QR và thẻ chỉ ghi nhận giao dịch trong hệ thống. Ứng dụng không kết nối cổng thanh toán và không trừ tiền thật. Mã QR trên biên nhận dùng để nhận vé.

[Chạy nhanh](#chạy-nhanh) · [Desktop Customer](#desktop-customer) · [Trợ lý AI](#trợ-lý-ai) · [Kiến trúc](#kiến-trúc) · [Cấu hình](#cấu-hình) · [API](#api) · [Kiểm thử](#kiểm-thử) · [Xử lý sự cố](#xử-lý-sự-cố)

## Giao diện v6

Ứng dụng Windows mở với giao diện sáng. Nút mặt trăng chuyển sang nền tối. Dịch vụ thành viên, biểu mẫu và bước xác nhận dùng chung vùng nội dung. Nút Quay lại đưa bạn về màn hình trước.

Trên web, truy cập `/khach`. Phim, Lịch chiếu, Bắp & nước và Vé của tôi thay đổi nội dung tại chỗ. Các đường dẫn vẫn mở trực tiếp được khi không có JavaScript. Chọn ghế và thanh toán tiếp tục dùng trang giao dịch riêng để máy chủ kiểm tra lại phiên và giỏ hàng.

## Dịch vụ thành viên

Đăng nhập rồi mở **Thành viên** trên thanh đầu trang hoặc **Menu** trên màn hình hẹp. Khi có tin chưa đọc, nút chuyển thành **Thông báo**. Màn hình dùng chung cho điểm thưởng, tin nhắn, danh sách chờ, quà tặng, chuyển vé, hóa đơn và hỗ trợ.

- **Điểm thưởng** hiển thị chi tiêu 12 tháng và từng lô điểm. Đổi điểm lấy voucher dùng một lần. Hệ thống kiểm tra hạn điểm khi mở dịch vụ hoặc đổi quà.
- **Chờ ghế** mở sơ đồ ngay cả khi suất hết vé. Chọn số ghế liền nhau rồi đăng ký. Máy chủ kiểm tra mỗi 30 giây. Khi nhận tin, vào **Danh sách chờ** và chọn **Nhận ghế** trước hạn.
- **Thẻ quà tặng** mô phỏng mua thẻ trong môi trường Development. Người gửi sao chép mã một lần và chuyển cho người nhận đã xác nhận. Người nhận kích hoạt rồi nhập mã GC- của thẻ tại bước thanh toán. QR hoặc thẻ tín dụng mô phỏng thanh toán phần thiếu.
- **Chuyển vé** chỉ áp dụng một lần cho đơn online một vé không kèm sản phẩm, chưa in hoặc nhận vé, còn hơn 45 phút trước giờ chiếu. Người nhận xác nhận trong ứng dụng desktop. Mã QR cũ mất hiệu lực. Người mua vẫn giữ thông tin chi tiêu, người nhận xem QR mới trong **Vé của tôi**.
- **Hóa đơn VAT** lưu yêu cầu và ghi nhận hoàn tiền. Cần kết nối nhà cung cấp để phát hành, gửi email, tính thuế theo dòng và tải PDF. Biên nhận trong ứng dụng không thay thế hóa đơn.
- **Hỗ trợ** nhận nội dung dạng văn bản và báo mất đồ. Phản hồi, tiến độ tìm kiếm và bàn giao thực tế cần quy trình xử lý của rạp. Chưa có tải ảnh hoặc cổng nhân viên mới.

API chạy migration `20261223100000_MemberServices` khi khởi động trên SQL Server. Cấu hình `Membership` trong `CinemaPOS.Api/appsettings.json` điều chỉnh ngưỡng hạng, hạn điểm, thời gian giữ ghế và mệnh giá. Không bật `Membership:DemoPayments` trên hệ thống thanh toán thật. Thông báo hoạt động trong ứng dụng, chưa có dịch vụ push bên ngoài.

## Chạy nhanh

Chuẩn bị Windows 10 hoặc 11, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) và SQL Server Express hoặc Developer. Ví dụ bên dưới dùng SQL Server cục bộ `.\SQLEXPRESS` với Windows Authentication. Tài khoản chạy API cần quyền tạo cơ sở dữ liệu demo và cập nhật lược đồ.

Mở hai cửa sổ PowerShell tại thư mục chứa [CinemaPOS.slnx](CinemaPOS.slnx). Có thể chạy luồng đặt vé cơ bản mà không cần khóa Gemini.

### 1. Khởi động API

Trong cửa sổ thứ nhất, dùng một cơ sở dữ liệu riêng cho buổi demo.

```powershell
dotnet restore CinemaPOS.slnx
dotnet build CinemaPOS.slnx --no-restore
$env:ConnectionStrings__Default = 'Server=.\SQLEXPRESS;Database=CinemaDb_Demo;Trusted_Connection=True;TrustServerCertificate=True'
$env:SeedDemoData = 'true'
dotnet run --project CinemaPOS.Api --no-build --launch-profile http
```

Đợi API thông báo đang lắng nghe tại `http://localhost:5298`. Giữ cửa sổ này mở. Lần chạy đầu có thể lâu hơn vì API áp dụng migration và tạo dữ liệu mẫu.

> Hai biến trên chỉ có hiệu lực trong phiên PowerShell hiện tại. Khi chạy lại ở cửa sổ mới hoặc bằng Rider, hãy đặt lại biến kết nối nếu muốn tiếp tục dùng `CinemaDb_Demo`. Cấu hình mặc định của dự án trỏ đến `CinemaDb`.

### 2. Mở ứng dụng khách

Trong cửa sổ thứ hai, kiểm tra API rồi chạy **`CinemaPOS.Customer`**.

```powershell
(Invoke-RestMethod 'http://localhost:5298/khach/api/app/phien').signedIn
dotnet run --project CinemaPOS.Customer --no-build
```

Giá trị `False` là bình thường với phiên mới chưa đăng nhập. Trong môi trường Development có dữ liệu mẫu, dùng mã thành viên `TV0001` và mật khẩu `CinemaDemo26!`, hoặc đăng ký tài khoản mới.

### 3. Thử đặt vé

1. Chọn **Đang chiếu**, mở một phim và chọn suất còn chỗ tại Hà Đông, Cầu Giấy hoặc Long Biên.
2. Đăng nhập khi ứng dụng yêu cầu. Chọn hai ghế thường và kiểm tra đồng hồ giữ ghế.
3. Chọn loại vé, thêm combo nếu muốn, sau đó thử mã `KM20VE`. Kiểm tra số tiền được giảm trước khi xác nhận.
4. Chọn QR hoặc thẻ và bấm **Xác nhận thanh toán**. Đối chiếu mã nhận vé trên biên nhận với đơn trong **Lịch sử giao dịch**.
5. Đăng xuất khi hoàn tất, nhất là trên máy dùng chung.

## Desktop Customer

| Màn hình | Thao tác chính |
| --- | --- |
| Trang chủ | Tìm phim theo tên, xem phim đang chiếu hoặc sắp chiếu, mở trợ lý |
| Chi tiết phim | Xem trailer, phân loại độ tuổi, đánh giá, cảnh báo tiết lộ tình tiết và các suất theo rạp |
| Lịch chiếu | Lọc theo ngày và rạp, xem giờ chiếu, phòng và số ghế còn trống |
| Chọn ghế | Giữ hoặc bỏ ghế, chọn loại vé, theo dõi thời hạn giữ, nhờ trợ lý tìm ghế |
| Thanh toán | Chọn combo, áp dụng một mã ưu đãi và kiểm tra báo giá từ máy chủ |
| Biên nhận và lịch sử | Xem mã QR, chi tiết vé, sản phẩm và giao dịch thuộc tài khoản |
| Tài khoản | Đăng ký, đăng nhập, xem hồ sơ, đổi mật khẩu và khôi phục bằng OTP |

**Hoàn vé online.** Trong **Vé của tôi**, chọn **Hoàn vé**, kiểm tra số tiền và xác nhận. Máy chủ cho phép hoàn cả đơn đã thanh toán khi còn ít nhất 45 phút trước giờ chiếu, chưa nhận vé hoặc bắp nước, chưa check-in và không có yêu cầu hoàn đang chờ. Ví dụ, suất 20 giờ có hạn hoàn lúc 19 giờ 15 theo giờ Việt Nam. Hoàn thành công sẽ giải phóng ghế và vô hiệu hóa mã nhận vé. Thanh toán QR và thẻ trong ứng dụng là mô phỏng. Đơn tại quầy tiếp tục theo quy trình nhân viên.

**Kiosk.** Nhấn `F11` để chuyển chế độ toàn màn hình và `Esc` để đóng lớp phủ. Với phiên đang hoạt động, ứng dụng cảnh báo sau 4 phút 30 giây không thao tác và bắt đầu đăng xuất sau 5 phút. Nếu máy chủ chưa xác nhận đăng xuất, màn hình bị khóa cho đến khi thử lại thành công.

**Khi mất kết nối.** Nếu đã bấm xác nhận mà chưa thấy biên nhận, hãy kiểm tra lịch sử trước khi tạo đơn khác. Nút **Thử lại cùng đơn** dùng lại báo giá cũ. Ứng dụng lưu mã đối chiếu tại `%LOCALAPPDATA%\CinemaPOS.Customer\PendingPayments` để tìm giao dịch đã hoàn tất khi thành viên đăng nhập lại trên cùng máy.

<details>
<summary>Giá vé và mã ưu đãi trên dữ liệu mẫu</summary>

Giá tham khảo cho suất 2D ngày thường, đơn vị đồng. Giá thực tế hiển thị theo báo giá của API.

| Loại vé | Ghế thường | Ghế VIP | Ghế đôi |
| --- | ---: | ---: | ---: |
| Adult | 75.000 | 85.000 | — |
| U22 | 55.000 | 65.000 | — |
| Children | 45.000 | 55.000 | — |
| Couple | — | — | 160.000/cặp |
| Couple U22 | — | — | 120.000/cặp |

`KM20VE` giảm 20% tiền vé, tối đa 60.000 đồng. `BAPFREE` yêu cầu giỏ có Bắp ngọt M. `VC50K` áp dụng cho đơn từ 150.000 đồng và có giới hạn lượt dùng. Dùng `KMHETHAN` hoặc `VCDADUNG` để kiểm tra thông báo từ chối. Hiệu lực phụ thuộc ngày tạo dữ liệu và các lượt đã sử dụng.

</details>

## Trợ lý AI

Khách có thể bắt đầu từ câu hỏi nhanh trên trang chủ hoặc mở trợ lý trong lúc chọn ghế. Bạn có thể thử cuộc trò chuyện sau.

- “Tối mai sau 20 giờ ở Cầu Giấy còn suất nào cho bốn người?”
- Chọn một suất trong kết quả rồi hỏi “Tìm giúp tôi bốn ghế ở giữa phòng.”
- “Lập đơn nháp chỉ có vé, không lấy combo.”

Với câu hỏi theo mẫu, hệ thống có thể gọi trực tiếp hàm tra cứu. Với câu hỏi tự do, Gemini đề xuất hàm và tham số. Máy chủ kiểm tra dữ liệu, đối chiếu ghế và tính tiền. **Trợ lý chỉ lập đơn nháp. Khách tự xác nhận thanh toán.**

- **Dừng** ngắt việc chờ phản hồi. Nếu lệnh đã đến máy chủ, hãy kiểm tra lại ghế đang giữ.
- **Cuộc trò chuyện mới** ẩn lịch sử cũ và giải phóng các ghế do trợ lý giữ. Ghế khách tự giữ trên sơ đồ được giữ nguyên.
- **Thiếu khóa hoặc dịch vụ AI gián đoạn** thì khách vẫn đặt vé thủ công. Trợ lý có thể tra cứu theo mẫu hoặc bằng các điều kiện nhận diện được. Chức năng kiểm duyệt và tạo bản tóm tắt mới cần dịch vụ AI.

Để bật Gemini, đặt `GEMINI_API_KEY` trong môi trường của **tiến trình API** trước khi chạy. Không đưa khóa vào ứng dụng khách, README hoặc tệp cấu hình được commit. Việc sử dụng mô hình thật có thể phát sinh chi phí theo [gói Gemini API](https://ai.google.dev/gemini-api/docs/billing).

## Kiến trúc

```mermaid
flowchart LR
    W["Desktop Customer<br/>WPF · MVVM"] --> C["CustomerApi"]
    C -->|HTTP / JSON| A["CustomerAppController"]
    C <-->|HTTP / NDJSON| B["CustomerChatController"]
    B --> D["Điều phối hội thoại"]
    D <-->|Khi cần| G["Gemini"]
    D --> S["Tra cứu · Giữ ghế · Đơn nháp"]
    A --> S
    A --> P["Báo giá · Thanh toán · Biên nhận"]
    S --> DB[("SQL Server")]
    P --> DB
```

| Dự án | Trách nhiệm |
| --- | --- |
| [CinemaPOS.Customer](CinemaPOS.Customer/) | Ứng dụng khách WPF. [Views](CinemaPOS.Customer/Views/) hiển thị giao diện, [ViewModels](CinemaPOS.Customer/ViewModels/) quản lý trạng thái, [CustomerApi](CinemaPOS.Customer/Services/CustomerApi.cs) xử lý HTTP và phiên |
| [CinemaPOS.Api](CinemaPOS.Api/) | ASP.NET Core, API khách hàng, dịch vụ đặt vé, tích hợp Gemini, EF Core và cổng web tại `/khach` |
| [CinemaPOS.Shared](CinemaPOS.Shared/) | DTO, trạng thái ghế và phương thức thanh toán dùng chung |
| [CinemaPOS.Customer.Tests](CinemaPOS.Customer.Tests/) | Kiểm thử luồng giao diện, phiên, thanh toán và trò chuyện của Desktop Customer |
| [CinemaPOS.Tests](CinemaPOS.Tests/) | Kiểm thử nghiệp vụ, API, dữ liệu và AI |

### Từ giữ ghế đến phát hành vé

[SeatHoldService](CinemaPOS.Api/Services/SeatHoldService.cs) quản lý chỗ theo cặp suất chiếu và ghế. Khi trợ lý đổi ghế, việc bỏ ghế cũ và giữ ghế mới diễn ra trong cùng giao dịch. Nếu đổi thất bại, lượt giữ cũ vẫn có hiệu lực đến hạn ban đầu.

[CustomerCheckoutModel](CinemaPOS.Api/Pages/CustomerCheckout.cshtml.cs) tạo báo giá gắn với phiên và suất chiếu. Khi khách xác nhận, [CheckoutService](CinemaPOS.Api/Services/CheckoutService.cs) kiểm tra lại điều kiện bán, ưu đãi và tồn kho. Combo trong giỏ chưa được trừ kho. Khóa `IdempotencyKey` giúp nhận diện yêu cầu xác nhận được gửi lại.

## Cấu hình

| Biến môi trường | Tiến trình | Công dụng |
| --- | --- | --- |
| `ConnectionStrings__Default` | API | Chuỗi kết nối SQL Server |
| `SeedDemoData` | API | Mặc định bật ở Development, tắt ở môi trường khác |
| `CustomerPortal__HoldMinutes` | API | Thời gian giữ ghế thủ công, mặc định 5 phút |
| `BookingChat__HoldMinutes` | API | Thời gian giữ ghế qua trợ lý, mặc định 7 phút |
| `Ai__ApiKey`, `BookingChat__ApiKey`, `GEMINI_API_KEY` | API | Khóa Gemini theo thứ tự ưu tiên từ trái sang phải |
| `Ai__Chat__Model`, `Ai__Review__Model` | API | Chọn mô hình cho hội thoại và đánh giá |
| `Jwt__Key` | API | Ngoài Development cần khóa riêng đủ dài, tối thiểu 32 byte |
| `CINEMAPOS_CUSTOMER_API_URL` | Desktop Customer | Ghi đè `Api.BaseUrl` khi khởi động ứng dụng |

**Cơ sở dữ liệu.** [SeedData](CinemaPOS.Api/Data/SeedData.cs) áp dụng migration SQL Server khi API khởi động. `SeedDemoData=false` chỉ tắt việc nạp dữ liệu mẫu. Hãy kiểm tra tên database và sao lưu dữ liệu quan trọng trước khi chạy bản API mới. Lịch mẫu được tạo cho tháng hiện tại và tháng kế tiếp, theo giờ Việt Nam.

**Máy kiosk.** Trong [appsettings.json của Customer](CinemaPOS.Customer/appsettings.json), đặt `Kiosk.FullScreen` thành `true` để mở toàn màn hình. Khi chạy khác máy, cấu hình API lắng nghe trên địa chỉ mạng phù hợp và đặt `CINEMAPOS_CUSTOMER_API_URL` thành URL HTTPS mà máy khách truy cập được. `localhost` luôn chỉ chính máy đang chạy ứng dụng.

## API

[CustomerAppController](CinemaPOS.Api/Controllers/CustomerAppController.cs) dùng tiền tố `/khach/api/app`. Máy khách lấy cookie phiên và token chống giả mạo từ `GET /khach/api/app/phien`, sau đó gửi token trong header `RequestVerificationToken` cho các yêu cầu POST.

<details>
<summary>Danh sách endpoint cho Desktop Customer</summary>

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
| GET | `/rap` | Danh sách rạp |
| GET | `/lich?date=YYYY-MM-DD&cinemaId={id}` | Lịch chiếu một ngày |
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
| POST | `/giao-dich/{orderId}/hoan` | Hoàn toàn bộ đơn online thuộc tài khoản hoặc phiên khách hiện tại |

</details>

[CustomerChatController](CinemaPOS.Api/Controllers/CustomerChatController.cs) dùng tiền tố `/khach/api/tro-ly`.

| Phương thức | Đường dẫn đầy đủ | Mục đích |
| --- | --- | --- |
| GET | `/khach/api/tro-ly` | Lịch sử và câu hỏi gợi ý |
| POST | `/khach/api/tro-ly/phien` | Bắt đầu phiên khách |
| POST | `/khach/api/tro-ly/tin-nhan` | Gửi câu hỏi và nhận từng dòng JSON qua NDJSON |
| GET | `/khach/api/tro-ly/tien-do` | Đọc lại trạng thái đặt vé hiện tại |
| POST | `/khach/api/tro-ly/moi` | Bắt đầu cuộc trò chuyện mới |

## Kiểm thử

Chạy từ thư mục gốc sau khi restore. Các lệnh sau giữ bộ đánh giá nội dung ở chế độ dữ liệu giả lập.

```powershell
$env:CINEMA_REVIEW_BENCHMARK = '0'
dotnet test CinemaPOS.Customer.Tests --no-restore
dotnet test CinemaPOS.Tests --no-restore
```

Để chạy cả các ca tích hợp SQL Server, dùng một instance phát triển có quyền tạo và xóa database thử nghiệm. Biến dưới đây nhận **tên máy chủ**, không phải tên database hoặc chuỗi kết nối.

```powershell
$env:CINEMA_CHAT_TEST_SERVER = '.\SQLEXPRESS'
dotnet test CinemaPOS.slnx --no-restore -m:1
```

Các ca yêu cầu SQL Server có thể bị bỏ qua nếu thiếu biến này. Chỉ đặt `CINEMA_REVIEW_BENCHMARK=1` khi chủ động đánh giá bằng Gemini thật. Kết quả chạy với dữ liệu giả lập kiểm tra luồng xử lý, không phản ánh độ chính xác của mô hình thật.

## Xử lý sự cố

| Hiện tượng | Cách kiểm tra |
| --- | --- |
| Desktop báo không kết nối được | Chạy lại lệnh kiểm tra `/khach/api/app/phien`. Đối chiếu cổng API, `Api.BaseUrl` và biến ghi đè trên máy khách. |
| Không thấy phim hoặc tài khoản mẫu | Kiểm tra đúng database trong cửa sổ chạy API, giá trị `SeedDemoData` và log khởi động. |
| Không xem được trailer | Kiểm tra phim có tệp MP4 tương ứng trên máy chủ và endpoint `GET /api/movies/{id}/trailer`. |
| Nút hỏi nhanh hoạt động nhưng câu tự do không có kết quả | Kiểm tra khóa Gemini của tiến trình API, giới hạn dịch vụ và thời gian truy vấn SQL trong log. |
| Lỗi khi xác nhận hoặc mất mạng giữa giao dịch | Kiểm tra lịch sử và trạng thái ghế. Nếu cần, thử lại cùng đơn trước khi lập đơn mới. |
| API báo lỗi migration | Kiểm tra quyền SQL, lịch sử `__EFMigrationsHistory` và [các migration](CinemaPOS.Api/Migrations/). Không xóa database đang có dữ liệu để xử lý lỗi khởi động. |
