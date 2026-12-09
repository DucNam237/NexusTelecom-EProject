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
        string customerName,
        string phone,
        string? email,
        string installationAddress,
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
        var plan = await _db.ServicePlans.FindAsync(servicePlanId);
        if (plan == null)
        {
            TempData["Error"] = "Please select a valid service plan.";
            return RedirectToAction(nameof(Index));
        }

        var shop = await _db.RetailShops.FindAsync(retailShopId);

        // Automatic Regional Infrastructure Check
        var infraCheck = NexusBusinessRules.CheckRegionalInfrastructure(
            shop,
            installationAddress.Trim(),
            plan.ConnectionType,
            hasExistingLandline);

        int nextOrderSerial = await _db.ServiceOrders.CountAsync() + 1;
        string orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextOrderSerial);

        while (await _db.ServiceOrders.AnyAsync(o => o.OrderCode == orderCode))
        {
            nextOrderSerial++;
            orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextOrderSerial);
        }

        var order = new ServiceOrder
        {
            OrderCode = orderCode,
            CustomerName = customerName.Trim(),
            Phone = phone.Trim(),
            Email = email?.Trim() ?? string.Empty,
            InstallationAddress = installationAddress.Trim(),
            AddressProofNumber = string.IsNullOrWhiteSpace(addressProofNumber) ? "ID-VERIFIED" : addressProofNumber.Trim(),
            ServicePlanId = servicePlanId,
            RetailShopId = retailShopId,
            NumberOfConnections = Math.Max(1, numberOfConnections),
            HasExistingLandline = hasExistingLandline,
            Status = infraCheck.IsEligible ? OrderStatus.AwaitingStaffConfirmation : OrderStatus.NotFeasible,
            TechnicalNote = infraCheck.TechnicalSummary,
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

        if (!vm.HasSearched)
        {
            // Nếu đang đăng nhập bằng tài khoản Khách hàng (Customer) và có SĐT, ưu tiên hiển thị đơn hàng của khách hàng đó
            var loggedPhone = User.FindFirst(System.Security.Claims.ClaimTypes.MobilePhone)?.Value;
            if (User.IsInRole(nameof(UserRole.Customer)) && !string.IsNullOrWhiteSpace(loggedPhone) && await ordersQuery.AnyAsync(o => o.Phone == loggedPhone))
            {
                vm.Phone = loggedPhone;
                vm.HasSearched = true;
                vm.MatchedOrders = await ordersQuery.Where(o => o.Phone == loggedPhone).OrderByDescending(o => o.OrderDate).ToListAsync();
            }
            else
            {
                vm.MatchedOrders = await ordersQuery.OrderByDescending(o => o.OrderDate).Take(10).ToListAsync();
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
    /// Cho phép Khách hàng tự cập nhật thông tin liên hệ hoặc đổi gói cước (Plan Change) theo đúng đặc tả đề bài
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCustomerOrder(int orderId, string phone, string installationAddress, int servicePlanId)
    {
        var order = await _db.ServiceOrders.FindAsync(orderId);
        if (order != null)
        {
            order.Phone = phone.Trim();
            order.InstallationAddress = installationAddress.Trim();
            order.ServicePlanId = servicePlanId;
            await _db.SaveChangesAsync();

            TempData["Success"] = $"Updated contact details & service plan for Order {order.OrderCode} successfully!";
            return RedirectToAction(nameof(Track), new { searchCode = order.OrderCode });
        }

        return RedirectToAction(nameof(Track));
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
            CustomerName = customerName.Trim(),
            PhoneOrAccountCode = phoneOrAccountCode?.Trim() ?? string.Empty,
            Subject = string.IsNullOrWhiteSpace(subject) ? "NEXUS Service Experience Review" : subject.Trim(),
            Content = content.Trim(),
            Rating = Math.Clamp(rating, 1, 5),
            CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = "Thank you for submitting your feedback to NEXUS TELECOM Quality Assurance!";
        return RedirectToAction(nameof(Index));
    }
}
