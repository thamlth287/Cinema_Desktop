namespace CinemaPOS.Shared.Dtos;

// DTO của app khách trên desktop (CinemaPOS.Customer) ↔ API /khach/api/app.
// Mọi giờ "Local" là giờ Việt Nam; giá và trạng thái ghế luôn do Backend tính.

public record CustomerSessionDto(bool SignedIn, bool IsMember, string? Name, string Token);

public record AppMovieDto(int Id, string Title, string Genre, string AgeRating, int DurationMinutes, string Format,
    string Description, string? Poster, bool HasTrailer, DateTime? NextShowLocal, double? Rating, int RatingCount);

public record AppReviewDto(int Id, int Rating, string Content, bool IsSpoiler, DateTime CreatedAtLocal);

public record AppMyReviewDto(int Id, int Rating, string Content, string Status, bool IsSpoiler, DateTime CreatedAtLocal);

public record AppCinemaDto(int Id, string Name);

public record AppScreeningDto(int Id, string Cinema, string Address, string Room, DateTime StartLocal, DateTime EndLocal,
    int AvailableSeats, string Movie = "", int MovieId = 0, string Format = "", bool IsDemo = false);

public record AppMovieDetailDto(AppMovieDto Movie, string? SummaryOverall, List<string> SummaryPros, List<string> SummaryCons,
    List<AppReviewDto> Reviews, bool CanReview, DateOnly Date, List<AppScreeningDto> Screenings, string? SummaryNote = null,
    AppMyReviewDto? MyReview = null);

/// <summary>Một loại vé có thể chọn cho ghế (cặp ghế đôi): Adult, U22, Children hoặc Couple, Couple U22, kèm giá thật.</summary>
public record AppTicketChoiceDto(string Code, string Name, decimal Price, bool RequiresIdCheck);

/// <summary>Dòng vé: SeatId là ghế đại diện (ghế đầu của cặp) để đổi loại vé; Choices rỗng khi chỉ có một loại.</summary>
public record AppBillLineDto(string Seats, string Name, decimal Price, int SeatId = 0, string Code = "", List<AppTicketChoiceDto>? Choices = null);

public record AppTicketTypeRequest(int SeatId, string Code);

public record AppSeatMapDto(int ShowtimeId, int MovieId, string MovieTitle, string Format, string Room, DateTime StartLocal,
    bool CanHold, DateTime? HoldExpiresUtc, List<SeatDto> Seats, List<AppBillLineDto> Bill, decimal TicketTotal,
    string? BillError, bool CanCheckout, string? Message, bool Failed = false, string TicketNote = "");

public record AppSeatsRequest(List<int> SeatIds);

public record AppComboLineDto(int ProductId, string Name, decimal Price, int Quantity);

public record AppQuoteRequest(int ShowtimeId, Dictionary<int, int>? Quantities, string? BenefitCode, string? Method, Guid? Draft);

public record AppQuoteDto(int ShowtimeId, List<AppBillLineDto> Tickets, List<AppComboLineDto> Combos, List<ProductDto> AvailableCombos,
    decimal Discount, decimal Total, string? QuoteToken, string? Error, string Method, string? BenefitCode, DateTime? HoldExpiresUtc,
    string TicketNote = "", string? RecoveryId = null, List<WalletOption>? Wallet = null, decimal GiftAmount = 0);

public record WalletOption(string Code, string Label);

public record AppConfirmRequest(int ShowtimeId, string QuoteToken);

public record AppQrPaymentRequest(int ShowtimeId, string QuoteToken);

public record AppQrPaymentDto(string Code, string PayUrl, decimal Amount, DateTime ExpiresAtUtc);

public record AppQrPaymentStatusDto(string Status, AppReceiptDto? Receipt = null, string? Error = null);

public record AppReceiptDto(int ShowtimeId, string BookingCode, bool IsRefunded, CheckoutResultDto? Receipt, string? OrderStatus = null,
    bool HasProducts = false, DateTime? ProductsCollectedLocal = null, Dictionary<string, DateTime?>? GateTimes = null);

public record AppMemberProfileDto(string Code, string FullName, string Phone, string? Email);

public record AppTransactionDto(int OrderId, string OrderCode, string? BookingCode, DateTime CreatedLocal,
    decimal Amount, string Status, string CinemaName, string Channel, string? Movie, DateTime? StartLocal, string? RecoveryId = null, bool CanRefund = false);

public record AppTransactionHistoryDto(AppMemberProfileDto? Profile, List<AppTransactionDto> Transactions);

public record AppBookingDto(int OrderId, int ShowtimeId, string Code, DateTime CreatedLocal, decimal Amount, string Status,
    string Movie, DateTime? StartLocal);

public record AppLoginRequest(string? Code, string? Password);

public record AppRegisterRequest(string? FullName, string? Phone, string? Password, string? ConfirmPassword, string? CardCode);

public record AppReviewRequest(int Rating, string? Content);

/// <summary>Quên mật khẩu: xin mã OTP gửi tới số điện thoại thành viên.</summary>
public record AppOtpRequest(string? Phone);

/// <summary>DemoCode chỉ có khi API chạy chế độ thử (không gửi SMS thật).</summary>
public record AppOtpSentDto(string Message, int ResendSeconds, string? DemoCode);

public record AppResetPasswordRequest(string? Phone, string? Code, string? NewPassword, string? ConfirmPassword);

public record AppChangePasswordRequest(string? CurrentPassword, string? NewPassword, string? ConfirmPassword);

public record AppMessageDto(string Message);
