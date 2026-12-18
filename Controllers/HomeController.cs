using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NexusFpt.Data;
using NexusFpt.Models;
using NexusFpt.Services;

namespace NexusFpt.Controllers;

public class HomeController : Controller
{
    private readonly NexusDbContext _db;

    public HomeController(NexusDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {       
        var vm = new HomeCustomerViewModel
        {
            Plans = await _db.ServicePlans.Where(p => p.IsActive).OrderBy(p => p.ConnectionType).ThenBy(p => p.BaseCharge).ToListAsync(),
            RetailShops = await _db.RetailShops.OrderBy(s => s.CityCode).ToListAsync(),
            RecentFeedbacks = await _db.CustomerFeedbacks.OrderByDescending(f => f.CreatedAt).Take(6).ToListAsync()
        };
        return View(vm);
    }

    /// <summary>
    /// Trang Đăng Ký Lắp Đặt Dịch Vụ Riêng Biệt (/Home/Order?planId=...)
    /// Bắt buộc khách hàng Đăng ký / Đăng nhập tài khoản Khách hàng trước khi đăng ký gói cước
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Order(int? planId = null, int connections = 1)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            string targetUrl = planId.HasValue
                ? $"/Home/Order?planId={planId.Value}&connections={Math.Clamp(connections, 1, 500)}"
                : "/Home/Order";
            TempData["Success"] = "Step 1 of 2: Please register a Customer Account (or sign in) to continue ordering your selected service plan!";
            return RedirectToAction("Register", "Auth", new { returnUrl = targetUrl });
        }

        var plans = await _db.ServicePlans.Where(p => p.IsActive).OrderBy(p => p.ConnectionType).ThenBy(p => p.BaseCharge).ToListAsync();
        var shops = await _db.RetailShops.OrderBy(s => s.CityCode).ToListAsync();

        ViewBag.SelectedPlanId = planId ?? plans.FirstOrDefault()?.Id ?? 1;
        ViewBag.SelectedConnections = Math.Clamp(connections, 1, 500);

        var vm = new HomeCustomerViewModel
        {
            Plans = plans,
            RetailShops = shops
        };
        return View(vm);
    }

    /// <summary>
    /// Live AJAX Endpoint: Automatically checks whether the customer's selected region/address has sufficient telecom infrastructure
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> CheckInfrastructure(int retailShopId, string? installationAddress, int servicePlanId, bool hasExistingLandline = false)
    {
        var shop = await _db.RetailShops.FindAsync(retailShopId);
        var plan = await _db.ServicePlans.FindAsync(servicePlanId);
        var connType = plan?.ConnectionType ?? ConnectionType.Broadband;

        var check = NexusBusinessRules.CheckRegionalInfrastructure(
            shop,
            installationAddress ?? string.Empty,
            connType,
            hasExistingLandline);

        return Json(new
        {
            isEligible = check.IsEligible,
            summary = check.TechnicalSummary,
            freePorts = check.FreePorts,
            cableDistanceMeters = check.CableDistanceMeters,
            cityCode = shop?.CityCode ?? "028",
            cityName = shop?.CityName ?? string.Empty
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PlaceOrder(
        string? customerName,
        string? phone,
        string? email,
        string? installationAddress,
        string? addressProofNumber,
        int servicePlanId,
        int retailShopId,
        int numberOfConnections = 1,
        bool hasExistingLandline = false)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            TempData["Error"] = "Please register or sign in to a Customer account before placing a service order.";
            return RedirectToAction("Register", "Auth", new { returnUrl = $"/Home/Order?planId={servicePlanId}&connections={numberOfConnections}" });
        }

        if (string.IsNullOrWhiteSpace(customerName) || string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(installationAddress))
        {
            TempData["Error"] = "Please fill in Customer Name, Contact Phone, and complete Installation Address.";
            return RedirectToAction(nameof(Order), new { planId = servicePlanId, connections = numberOfConnections });
        }

        var plan = await _db.ServicePlans.FindAsync(servicePlanId);
        if (plan == null || !plan.IsActive)
        {
            TempData["Error"] = "Selected service plan is invalid or currently unavailable.";
            return RedirectToAction(nameof(Order));
        }

        var shop = await _db.RetailShops.FindAsync(retailShopId);
        if (shop == null)
        {
            TempData["Error"] = "Please select a valid Retail Outlet / Province.";
            return RedirectToAction(nameof(Order), new { planId = servicePlanId, connections = numberOfConnections });
        }

        int? customerUserId = null;
        if (User.IsInRole(nameof(UserRole.Customer)) && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int uid))
        {
            customerUserId = uid;
        }

        string cleanCustomerName = NexusBusinessRules.Truncate(customerName, 100);
        string cleanPhone = NexusBusinessRules.Truncate(phone, 20);
        string cleanAddress = NexusBusinessRules.Truncate(installationAddress, 250);

        // Automatic Regional Infrastructure Check
        var infraCheck = NexusBusinessRules.CheckRegionalInfrastructure(
            shop,
            cleanAddress,
            plan.ConnectionType,
            hasExistingLandline);

        var existingOrderCodes = await _db.ServiceOrders.Select(o => o.OrderCode).ToListAsync();
        int maxOrderSerial = existingOrderCodes
            .Select(c => c.Length > 1 && int.TryParse(c.Substring(1), out int n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        int nextOrderSerial = maxOrderSerial + 1;
        string orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextOrderSerial);

        while (await _db.ServiceOrders.AnyAsync(o => o.OrderCode == orderCode))
        {
            nextOrderSerial++;
            orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextOrderSerial);
        }

        var order = new ServiceOrder
        {
            OrderCode = orderCode,
            CustomerName = cleanCustomerName,
            Phone = cleanPhone,
            Email = NexusBusinessRules.Truncate(email, 100),
            InstallationAddress = cleanAddress,
            AddressProofNumber = string.IsNullOrWhiteSpace(addressProofNumber) ? "ID-VERIFIED" : NexusBusinessRules.Truncate(addressProofNumber, 100),
            CustomerUserId = customerUserId,
            ServicePlanId = servicePlanId,
            RetailShopId = retailShopId,
            NumberOfConnections = Math.Clamp(numberOfConnections, 1, 500),
            HasExistingLandline = hasExistingLandline,
            Status = infraCheck.IsEligible ? OrderStatus.AwaitingStaffConfirmation : OrderStatus.NotFeasible,
            TechnicalNote = NexusBusinessRules.Truncate(infraCheck.TechnicalSummary, 300),
            OrderDate = DateTime.Now
        };

        _db.ServiceOrders.Add(order);
        await _db.SaveChangesAsync();

        decimal bulkDiscount = NexusBusinessRules.CalculateBulkDiscountPercent(order.NumberOfConnections);
        string discountMsg = bulkDiscount > 0
            ? $" • Corporate Bulk Discount: {bulkDiscount}% OFF ({order.NumberOfConnections} lines)."
            : string.Empty;

        if (infraCheck.IsEligible)
        {
            TempData["Success"] = $"Infrastructure Verified (PASSED — {infraCheck.FreePorts} free ports)! Order ID: {order.OrderCode}{discountMsg} Our Retail Staff has been notified and will call you to confirm before forwarding to Technical Staff.";
        }
        else
        {
            TempData["Error"] = $"Order {order.OrderCode} recorded, but Automatic Regional Infrastructure Check FAILED: This remote/offshore area does not currently have available port coverage.";
        }

        return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
    }

    /// <summary>
    /// Tra cứu & Tìm kiếm nâng cao (Advanced Search) đủ 5 tiêu chí trong đề bài:
    /// 1. Unique ID (Order ID 11 ký tự / Account ID 16 ký tự)
    /// 2. Tên khách hàng (Name)
    /// 3. Loại kết nối (Type of connection)
    /// 4. Ngày / Khoảng thời gian đăng ký (Date or period of application)
    /// 5. Số điện thoại liên hệ (Contact number)
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Track(
        string? searchCode,
        string? customerName,
        string? phone,
        ConnectionType? connectionType,
        DateTime? fromDate,
        DateTime? toDate)
    {
        var vm = new TrackSearchViewModel
        {
            SearchCode = searchCode?.Trim(),
            CustomerName = customerName?.Trim(),
            Phone = phone?.Trim(),
            ConnectionType = connectionType,
            FromDate = fromDate,
            ToDate = toDate,
            AvailablePlans = await _db.ServicePlans.Where(p => p.IsActive).OrderBy(p => p.ConnectionType).ThenBy(p => p.BaseCharge).ToListAsync(),
            HasSearched = !string.IsNullOrWhiteSpace(searchCode)
                          || !string.IsNullOrWhiteSpace(customerName)
                          || !string.IsNullOrWhiteSpace(phone)
                          || connectionType.HasValue
                          || fromDate.HasValue
                          || toDate.HasValue
        };

        var ordersQuery = _db.ServiceOrders
            .Include(o => o.ServicePlan)
            .Include(o => o.RetailShop)
            .Include(o => o.ConnectionAccount)
                .ThenInclude(a => a!.Equipment)
            .Include(o => o.ConnectionAccount)
                .ThenInclude(a => a!.Bills)
            .AsQueryable();

        bool isInternalStaff = User.IsInRole(nameof(UserRole.Admin))
                               || User.IsInRole(nameof(UserRole.RetailEmployee))
                               || User.IsInRole(nameof(UserRole.Technical))
                               || User.IsInRole(nameof(UserRole.Accounts));
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int loggedUserId);
        string loggedPhone = User.FindFirst(ClaimTypes.MobilePhone)?.Value?.Trim() ?? string.Empty;

        // Signed-in Customers can ONLY inspect orders belonging to their own account
        if (User.IsInRole(nameof(UserRole.Customer)))
        {
            ordersQuery = ordersQuery.Where(o =>
                (loggedUserId > 0 && o.CustomerUserId == loggedUserId) ||
                (!string.IsNullOrEmpty(loggedPhone) && o.Phone == loggedPhone));
        }

        if (!vm.HasSearched)
        {
            if (isInternalStaff)
            {
                vm.MatchedOrders = await ordersQuery.OrderByDescending(o => o.OrderDate).Take(10).ToListAsync();
            }
            else if (User.IsInRole(nameof(UserRole.Customer)))
            {
                vm.MatchedOrders = await ordersQuery.OrderByDescending(o => o.OrderDate).ToListAsync();
            }
            else
            {
                // Do NOT leak recent customer orders/PII to unauthenticated visitors before searching
                vm.MatchedOrders = new List<ServiceOrder>();
            }
        }
        else if (!isInternalStaff && !User.IsInRole(nameof(UserRole.Customer)))
        {
            // Unauthenticated guests: ONLY exact 11-char OrderCode or exact 16-char AccountCode lookup (no wildcard browsing by Phone/Type)
            if (string.IsNullOrWhiteSpace(vm.SearchCode))
            {
                TempData["Error"] = "Guest tracking requires an exact 11-character Order ID or 16-character Account ID. Please sign in to use full 5-criteria search.";
                vm.MatchedOrders = new List<ServiceOrder>();
            }
            else
            {
                string exactCode = vm.SearchCode.ToUpperInvariant();
                vm.MatchedOrders = await ordersQuery
                    .Where(o => o.OrderCode.ToUpper() == exactCode ||
                                (o.ConnectionAccount != null && o.ConnectionAccount.AccountCode.ToUpper() == exactCode))
                    .OrderByDescending(o => o.OrderDate)
                    .ToListAsync();
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(vm.SearchCode))
            {
                string code = vm.SearchCode.ToUpperInvariant();
                ordersQuery = ordersQuery.Where(o =>
                    o.OrderCode.ToUpper().Contains(code) ||
                    (o.ConnectionAccount != null && o.ConnectionAccount.AccountCode.ToUpper().Contains(code)));
            }

            if (!string.IsNullOrWhiteSpace(vm.CustomerName))
            {
                string name = vm.CustomerName.ToLowerInvariant();
                ordersQuery = ordersQuery.Where(o => o.CustomerName.ToLower().Contains(name));
            }

            if (!string.IsNullOrWhiteSpace(vm.Phone))
            {
                ordersQuery = ordersQuery.Where(o => o.Phone.Contains(vm.Phone));
            }

            if (vm.ConnectionType.HasValue)
            {
                ordersQuery = ordersQuery.Where(o => o.ServicePlan != null && o.ServicePlan.ConnectionType == vm.ConnectionType.Value);
            }

            if (vm.FromDate.HasValue)
            {
                DateTime start = vm.FromDate.Value.Date;
                ordersQuery = ordersQuery.Where(o => o.OrderDate >= start);
            }

            if (vm.ToDate.HasValue)
            {
                DateTime end = vm.ToDate.Value.Date.AddDays(1).AddTicks(-1);
                ordersQuery = ordersQuery.Where(o => o.OrderDate <= end);
            }

            vm.MatchedOrders = await ordersQuery.OrderByDescending(o => o.OrderDate).ToListAsync();
        }

        vm.MatchedAccounts = vm.MatchedOrders
            .Where(o => o.ConnectionAccount != null)
            .Select(o => o.ConnectionAccount!)
            .ToList();

        return View(vm);
    }

    /// <summary>
    /// Cho phép Khách hàng chính chủ (hoặc Admin / Nhân viên Quầy) cập nhật thông tin liên hệ hoặc đổi gói cước
    /// trước khi đơn được kích hoạt hoàn tất (Connected)
    /// </summary>
    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCustomerOrder(int orderId, string? phone, string? installationAddress, int servicePlanId)
    {
        if (string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(installationAddress))
        {
            TempData["Error"] = "Please provide both Contact Phone and Installation Address.";
            return RedirectToAction(nameof(Track));
        }

        var order = await _db.ServiceOrders
            .Include(o => o.RetailShop)
            .Include(o => o.ServicePlan)
            .FirstOrDefaultAsync(o => o.Id == orderId);

        if (order == null)
        {
            TempData["Error"] = "Service order not found.";
            return RedirectToAction(nameof(Track));
        }

        bool isStaffOrAdmin = User.IsInRole(nameof(UserRole.Admin)) || User.IsInRole(nameof(UserRole.RetailEmployee));
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int loggedUserId);
        string loggedPhone = User.FindFirst(ClaimTypes.MobilePhone)?.Value?.Trim() ?? string.Empty;
        string loggedUsername = User.FindFirst("Username")?.Value?.Trim() ?? string.Empty;
        bool isOwner = (loggedUserId > 0 && order.CustomerUserId == loggedUserId)
                       || (!string.IsNullOrEmpty(loggedPhone) && (order.Phone == loggedPhone || order.Phone == loggedUsername));

        if (!isStaffOrAdmin && !isOwner)
        {
            TempData["Error"] = "Security Access Control: You can only modify service orders belonging to your own account.";
            return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
        }

        if (order.Status == OrderStatus.Connected || order.Status == OrderStatus.NotFeasible)
        {
            TempData["Error"] = $"Order {order.OrderCode} is already {order.Status} and cannot be edited online. Please contact Support 1800 9988.";
            return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
        }

        var newPlan = await _db.ServicePlans.FindAsync(servicePlanId);
        if (newPlan == null || !newPlan.IsActive)
        {
            TempData["Error"] = "Selected service plan is invalid or no longer active.";
            return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
        }

        if (order.ServicePlan != null && newPlan.ConnectionType != order.ServicePlan.ConnectionType)
        {
            TempData["Error"] = $"Cannot switch from {order.ServicePlan.ConnectionType} to {newPlan.ConnectionType} because it changes your Order ID prefix ({order.OrderCode[0]}). Please place a new order for a different connection type.";
            return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
        }

        if (order.CustomerUserId == null && loggedUserId > 0 && User.IsInRole(nameof(UserRole.Customer)))
        {
            order.CustomerUserId = loggedUserId;
        }

        order.Phone = NexusBusinessRules.Truncate(phone, 20);
        order.InstallationAddress = NexusBusinessRules.Truncate(installationAddress, 250);
        order.ServicePlanId = servicePlanId;

        // Re-verify regional infrastructure when customer changes address or plan
        var infraCheck = NexusBusinessRules.CheckRegionalInfrastructure(
            order.RetailShop,
            order.InstallationAddress,
            newPlan.ConnectionType,
            order.HasExistingLandline);

        order.Status = infraCheck.IsEligible ? OrderStatus.AwaitingStaffConfirmation : OrderStatus.NotFeasible;
        order.TechnicalNote = NexusBusinessRules.Truncate($"[UPDATED & RE-VERIFIED] {infraCheck.TechnicalSummary}", 300);

        await _db.SaveChangesAsync();

        TempData["Success"] = $"Updated contact details & service plan for Order {order.OrderCode} (infrastructure re-verified)!";
        return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitFeedback(string customerName, string? phoneOrAccountCode, string subject, string content, int rating = 5)
    {
        if (string.IsNullOrWhiteSpace(customerName) || string.IsNullOrWhiteSpace(content))
        {
            TempData["Error"] = "Please fill in all required feedback fields.";
            return RedirectToAction(nameof(Index));
        }

        _db.CustomerFeedbacks.Add(new CustomerFeedback
        {
            CustomerName = NexusBusinessRules.Truncate(customerName, 100),
            PhoneOrAccountCode = NexusBusinessRules.Truncate(phoneOrAccountCode, 30),
            Subject = string.IsNullOrWhiteSpace(subject) ? "NEXUS Service Experience Review" : NexusBusinessRules.Truncate(subject, 150),
            Content = NexusBusinessRules.Truncate(content, 1000),
            Rating = Math.Clamp(rating, 1, 5),
            CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = "Thank you for submitting your feedback to NEXUS TELECOM Quality Assurance!";
        return RedirectToAction(nameof(Index));
    }
}
