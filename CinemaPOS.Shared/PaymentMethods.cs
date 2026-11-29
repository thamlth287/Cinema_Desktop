namespace CinemaPOS.Shared;

// Hình thức thanh toán (mục 3.6 spec)
public static class PaymentMethods
{
    public const string Cash = "Cash";
    public const string QR = "QR";               // MVP: mô phỏng
    public const string Credit = "Credit";       // MVP: mô phỏng
    public const string GiftCard = "GiftCard";   // làm ở bước ưu đãi
    public const string PaymentCode = "PaymentCode";

    public static bool IsSimulated(string m) => m is QR or Credit;
}
