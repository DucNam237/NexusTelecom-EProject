using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace NexusFpt.Models;

/// <summary>
/// Các vai trò người dùng trong hệ thống Nexus - FPT Telecom
/// </summary>
public enum UserRole
{
    Admin = 0,          // Quản trị viên / Giám đốc Chi nhánh
    RetailEmployee = 1, // Nhân viên Quầy giao dịch (VPGD)
    Technical = 2,      // Kỹ thuật viên khảo sát & lắp đặt (TIN/PNC)
    Accounts = 3,       // Bộ phận Kế toán & Quản lý Cước
    Customer = 4        // Tài khoản Khách hàng (Đăng ký lắp mạng, Tra cứu đơn & Hóa đơn cá nhân)
}

/// <summary>
/// Loại kết nối viễn thông (D: Dial-Up, B: Broadband, T: Telephone/Landline)
/// </summary>
public enum ConnectionType
{
    DialUp,     // Mã chữ cái đầu: D (Đặt cọc $325)
    Broadband,  // Mã chữ cái đầu: B (Đặt cọc $500)
    Landline    // Mã chữ cái đầu: T (Đặt cọc $250)
}

/// <summary>
/// Status of a Service Order throughout its automated & operational lifecycle
/// </summary>
public enum OrderStatus
{
    PendingFeasibility = 0,        // Awaiting technical site survey
    Feasible = 1,                  // Staff confirmed by phone & forwarded to Technical — ready for installation
    NotFeasible = 2,               // Area lacks infrastructure / out of cable range / canceled
    Connected = 3,                 // Activated with 16-character Account ID
    AwaitingStaffConfirmation = 4  // Auto infrastructure check PASSED — notified Retail Staff to call customer & confirm
}

/// <summary>
/// Trạng thái hoạt động của hợp đồng kết nối (Connection)
/// </summary>
public enum ConnectionStatus
{
    Active,              // Đang hoạt động
    TemporarilyInactive, // Tạm ngưng dịch vụ
    PermanentlyInactive  // Hủy hợp đồng vĩnh viễn
}

/// <summary>
/// Văn phòng giao dịch (Retail Shop / VPGD FPT Telecom) kèm mã thành phố 3 chữ số
/// </summary>
public class RetailShop
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string ShopName { get; set; } = string.Empty;

    [Required, StringLength(50)]
    public string CityName { get; set; } = string.Empty;

    /// <summary>
    /// Mã thành phố 3 chữ số dùng để ghép vào Account ID 16 ký tự (VD: 024 Hà Nội, 028 TP.HCM, 023 Đà Nẵng)
    /// </summary>
    [Required, StringLength(3, MinimumLength = 3)]
    public string CityCode { get; set; } = "028";

    [StringLength(200)]
    public string Address { get; set; } = string.Empty;

    [StringLength(20)]
    public string ContactPhone { get; set; } = string.Empty;
}

/// <summary>
/// Nhân viên hệ thống (Admin, VPGD, Kỹ thuật, Kế toán)
/// </summary>
public class Employee
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(50)]
    public string EmployeeCode { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string FullName { get; set; } = string.Empty;

    [Required, StringLength(50)]
    public string Username { get; set; } = string.Empty;

    [Required, StringLength(255)]
    public string Password { get; set; } = string.Empty;

    public UserRole Role { get; set; }

    [StringLength(20)]
    public string Phone { get; set; } = string.Empty;

    public int? RetailShopId { get; set; }
    public RetailShop? RetailShop { get; set; }
}

/// <summary>
/// Nhà cung cấp thiết bị viễn thông (Modem, Router, Converter...)
/// </summary>
public class Vendor
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string VendorName { get; set; } = string.Empty;

    [StringLength(100)]
    public string ContactPerson { get; set; } = string.Empty;

    [StringLength(20)]
    public string Phone { get; set; } = string.Empty;

    [StringLength(200)]
    public string Address { get; set; } = string.Empty;
}

/// <summary>
/// Thiết bị phần cứng / Tồn kho (Modem, Router...) cấp cho khách hàng khi lắp đặt
/// </summary>
public class Equipment
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string EquipmentName { get; set; } = string.Empty;

    /// <summary>
    /// Loại thiết bị: Modem hoặc Router
    /// </summary>
    [Required, StringLength(50)]
    public string Category { get; set; } = "Modem";

    public int StockQuantity { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitPrice { get; set; }

    public int VendorId { get; set; }
    public Vendor? Vendor { get; set; }
}

/// <summary>
/// Gói cước dịch vụ (Service Plan) theo chuẩn bảng giá đề bài Nexus + tên thương mại FPT Telecom
/// </summary>
public class ServicePlan
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(120)]
    public string PlanName { get; set; } = string.Empty;

    public ConnectionType ConnectionType { get; set; }

    /// <summary>
    /// Nhóm gói cước: Hourly Basis, Unlimited 28Kbps/56Kbps/64Kbps/128Kbps, Local Plan, STD Plan
    /// </summary>
    [StringLength(80)]
    public string SubCategory { get; set; } = string.Empty;

    /// <summary>
    /// Chu kỳ / Thời hạn: 1 Month, 3 Months, 6 Months, Quarterly, Yearly
    /// </summary>
    [StringLength(50)]
    public string Validity { get; set; } = "1 Month";

    /// <summary>
    /// Giá cước thuê bao/gói chính (USD theo đề bài)
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal BaseCharge { get; set; }

    /// <summary>
    /// Tiền đặt cọc bắt buộc theo loại kết nối (DialUp: $325, Broadband: $500, Landline: $250)
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal SecurityDeposit { get; set; }

    /// <summary>
    /// Chi tiết cước gọi phụ trội (nếu là Landline Local/STD) hoặc mô tả băng thông
    /// </summary>
    [StringLength(300)]
    public string CallChargeDetails { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Đơn đăng ký lắp đặt dịch vụ (Customer Order) với mã OrderCode 11 ký tự
/// </summary>
public class ServiceOrder
{
    [Key]
    public int Id { get; set; }

    /// <summary>
    /// Mã Order ID 11 ký tự chuẩn đề bài: [D/B/T] + 10 chữ số tăng dần (VD: B0000000001)
    /// </summary>
    [Required, StringLength(11)]
    public string OrderCode { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string CustomerName { get; set; } = string.Empty;

    [Required, StringLength(20)]
    public string Phone { get; set; } = string.Empty;

    [StringLength(100)]
    public string Email { get; set; } = string.Empty;

    [Required, StringLength(250)]
    public string InstallationAddress { get; set; } = string.Empty;

    [StringLength(100)]
    public string AddressProofNumber { get; set; } = string.Empty;

    /// <summary>
    /// Số lượng đường truyền đăng ký (dùng để tính chiết khấu Bulk/Corporate: 10-15: 25%, 15-25: 50%, 25-50: 75%, >50: 100%)
    /// </summary>
    [Range(1, 500)]
    public int NumberOfConnections { get; set; } = 1;

    /// <summary>
    /// Khách hàng đã có sẵn đường dây điện thoại cố định (Landline) của nhà mạng chưa (bắt buộc khi đăng ký Dial-Up)
    /// </summary>
    public bool HasExistingLandline { get; set; }

    public int? CustomerUserId { get; set; }

    public int ServicePlanId { get; set; }
    public ServicePlan? ServicePlan { get; set; }

    public int RetailShopId { get; set; }
    public RetailShop? RetailShop { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.PendingFeasibility;

    [StringLength(300)]
    public string TechnicalNote { get; set; } = string.Empty;

    public DateTime OrderDate { get; set; } = DateTime.Now;

    public ConnectionAccount? ConnectionAccount { get; set; }
}

/// <summary>
/// Hợp đồng Kết nối (Connection Account) sau khi khảo sát khả thi và lắp đặt thành công.
/// Sở hữu mã AccountCode 16 ký tự chuẩn đề bài.
/// </summary>
public class ConnectionAccount
{
    [Key]
    public int Id { get; set; }

    /// <summary>
    /// Mã Account ID 16 ký tự chuẩn đề bài: [D/B/T (1)] + [Mã TP (3)] + [Số thứ tự (12)]
    /// Ví dụ: B028000000000001
    /// </summary>
    [Required, StringLength(16)]
    public string AccountCode { get; set; } = string.Empty;

    /// <summary>
    /// Mã khách hàng 10 chữ số dùng để quản lý hồ sơ khách hàng
    /// </summary>
    [Required, StringLength(10)]
    public string CustomerPin { get; set; } = string.Empty;

    public int ServiceOrderId { get; set; }
    public ServiceOrder? ServiceOrder { get; set; }

    public int? EquipmentId { get; set; }
    public Equipment? Equipment { get; set; }

    public ConnectionStatus Status { get; set; } = ConnectionStatus.Active;

    public DateTime ActivatedDate { get; set; } = DateTime.Now;

    /// <summary>
    /// Phần trăm chiết khấu doanh nghiệp (Bulk Discount: 0%, 25%, 50%, 75%, 100%)
    /// </summary>
    [Column(TypeName = "decimal(5,2)")]
    public decimal DiscountPercent { get; set; }

    public List<Bill> Bills { get; set; } = new();
}

/// <summary>
/// Hóa đơn cước trả sau (Postpaid Bill) do bộ phận Kế toán (Accounts) phát hành
/// </summary>
public class Bill
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(30)]
    public string BillNumber { get; set; } = string.Empty;

    public int ConnectionAccountId { get; set; }
    public ConnectionAccount? ConnectionAccount { get; set; }

    [StringLength(30)]
    public string BillingMonth { get; set; } = string.Empty;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PlanRentalAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal SecurityDepositAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UsageOrCallCharges { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal EquipmentReplacementCharge { get; set; }

    /// <summary>
    /// Số tiền được giảm theo chính sách Bulk/Corporate Scheme
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal DiscountAmount { get; set; }

    /// <summary>
    /// Thuế dịch vụ 12.24% theo đúng quy định trong đề bài
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal ServiceTaxAmount { get; set; }

    /// <summary>
    /// Tổng tiền thanh toán sau thuế
    /// </summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TotalAmount { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal PaidAmount { get; set; }

    [NotMapped]
    public decimal DueAmount => Math.Max(0, TotalAmount - PaidAmount);

    public bool IsPaid => DueAmount <= 0;

    [StringLength(100)]
    public string PaymentChannel { get; set; } = string.Empty;

    public DateTime GeneratedDate { get; set; } = DateTime.Now;
    public DateTime DueDate { get; set; } = DateTime.Now.AddDays(15);
    public DateTime? PaidDate { get; set; }
}

/// <summary>
/// Ý kiến phản hồi của khách hàng (Customer Feedback)
/// </summary>
public class CustomerFeedback
{
    [Key]
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string CustomerName { get; set; } = string.Empty;

    [StringLength(30)]
    public string PhoneOrAccountCode { get; set; } = string.Empty;

    [Required, StringLength(150)]
    public string Subject { get; set; } = string.Empty;

    [Required, StringLength(1000)]
    public string Content { get; set; } = string.Empty;

    [Range(1, 5)]
    public int Rating { get; set; } = 5;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

