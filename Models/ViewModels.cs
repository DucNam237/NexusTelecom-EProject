namespace NexusFpt.Models;

/// <summary>
/// ViewModel cho Trang chủ & Cổng thông tin khách hàng NEXUS TELECOM
/// </summary>
public class HomeCustomerViewModel
{
    public List<ServicePlan> Plans { get; set; } = new();
    public List<RetailShop> RetailShops { get; set; } = new();
    public List<CustomerFeedback> RecentFeedbacks { get; set; } = new();
}

/// <summary>
/// ViewModel cho chức năng Tra cứu trạng thái Đơn hàng (Order ID 11 ký tự),
/// Hợp đồng kết nối (Account ID 16 ký tự) & Tìm kiếm nâng cao (Advanced Search) đủ 5 tiêu chí đề bài:
/// 1. Unique ID (Order ID / Account ID)
/// 2. Tên khách hàng (Customer Name)
/// 3. Loại kết nối (Connection Type)
/// 4. Ngày / Khoảng thời gian đăng ký (FromDate - ToDate)
/// 5. Số điện thoại liên hệ (Contact Number)
/// </summary>
public class TrackSearchViewModel
{
    public string? SearchCode { get; set; }
    public string? CustomerName { get; set; }
    public string? Phone { get; set; }
    public ConnectionType? ConnectionType { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }

    public List<ServiceOrder> MatchedOrders { get; set; } = new();
    public List<ConnectionAccount> MatchedAccounts { get; set; } = new();
    public List<ServicePlan> AvailablePlans { get; set; } = new();
    public bool HasSearched { get; set; }
}

/// <summary>
/// ViewModel tổng hợp cho Bảng điều khiển Nội bộ (Portal & Admin)
/// </summary>
public class PortalDashboardViewModel
{
    public string CurrentUserFullName { get; set; } = string.Empty;
    public UserRole CurrentRole { get; set; }
    public string ActiveTab { get; set; } = "overview";

    public List<ServiceOrder> Orders { get; set; } = new();
    public List<ConnectionAccount> Accounts { get; set; } = new();
    public List<Bill> Bills { get; set; } = new();
    public List<ServicePlan> Plans { get; set; } = new();
    public List<RetailShop> Shops { get; set; } = new();
    public List<Equipment> Equipments { get; set; } = new();
    public List<Vendor> Vendors { get; set; } = new();
    public List<Employee> Employees { get; set; } = new();
    public List<CustomerFeedback> Feedbacks { get; set; } = new();
}
