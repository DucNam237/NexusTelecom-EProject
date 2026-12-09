using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NexusFpt.Data;
using NexusFpt.Models;
using NexusFpt.Services;

namespace NexusFpt.Controllers;

/// <summary>
/// Controller Quản Trị Hệ Thống Độc Lập (Dedicated Admin Portal)
/// Tách biệt hoàn toàn khỏi giao diện Khách hàng và giao diện Nhân viên Nghiệp vụ.
/// Đảm nhận: Quản lý Gói cước (Thêm/Sửa/Xóa/Tìm kiếm), Điểm giao dịch, Nhà cung cấp, Kho thiết bị & Nhân viên.
/// </summary>
[Authorize(Roles = nameof(UserRole.Admin))]
public class AdminController : Controller
{
    private readonly NexusDbContext _db;

    public AdminController(NexusDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Trang Đăng nhập riêng biệt dành cho Admin (Manager) theo đúng yêu cầu đề bài
    /// </summary>
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login()
    {
        if (User.Identity?.IsAuthenticated == true && User.IsInRole(nameof(UserRole.Admin)))
        {
            return RedirectToAction(nameof(Index));
        }
        return RedirectToAction("Login", "Auth");
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string username, string password)
    {
        var admin = await _db.Employees
            .Include(e => e.RetailShop)
            .FirstOrDefaultAsync(e => e.Username == username && e.Password == password && e.Role == UserRole.Admin);

        if (admin == null)
        {
            TempData["Error"] = "Tài khoản không tồn tại hoặc không có quyền Quản trị viên (Admin)!";
            return View();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new(ClaimTypes.Name, admin.FullName),
            new("Username", admin.Username),
            new(ClaimTypes.Role, admin.Role.ToString()),
            new("ShopName", admin.RetailShop?.ShopName ?? "Trụ sở Trung tâm NEXUS")
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));

        TempData["Success"] = $"Chào mừng Quản trị viên {admin.FullName} truy cập Hệ thống Quản trị NEXUS!";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 1. Bảng điều khiển Tổng quan Admin (Dashboard & Phản hồi khách hàng)
    /// </summary>
    public async Task<IActionResult> Index()
    {
        var vm = new PortalDashboardViewModel
        {
            CurrentUserFullName = User.Identity?.Name ?? "Administrator",
            CurrentRole = UserRole.Admin,
            ActiveTab = "dashboard",
            Orders = await _db.ServiceOrders.Include(o => o.ServicePlan).Include(o => o.RetailShop).OrderByDescending(o => o.OrderDate).ToListAsync(),
            Accounts = await _db.ConnectionAccounts.Include(a => a.ServiceOrder).OrderByDescending(a => a.ActivatedDate).ToListAsync(),
            Bills = await _db.Bills.Include(b => b.ConnectionAccount).ThenInclude(a => a!.ServiceOrder).OrderByDescending(b => b.GeneratedDate).ToListAsync(),
            Plans = await _db.ServicePlans.ToListAsync(),
            Shops = await _db.RetailShops.ToListAsync(),
            Equipments = await _db.Equipments.Include(e => e.Vendor).ToListAsync(),
            Vendors = await _db.Vendors.ToListAsync(),
            Employees = await _db.Employees.Include(e => e.RetailShop).ToListAsync(),
            Feedbacks = await _db.CustomerFeedbacks.OrderByDescending(f => f.CreatedAt).ToListAsync()
        };
        return View(vm);
    }

    /// <summary>
    /// 2. Quản lý Gói cước & Bảng giá (Tìm kiếm, Thêm mới, Cập nhật, Xóa)
    /// </summary>
    public async Task<IActionResult> Plans(string? search, ConnectionType? type)
    {
        var query = _db.ServicePlans.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string kw = search.Trim().ToLower();
            query = query.Where(p => p.PlanName.ToLower().Contains(kw) || p.SubCategory.ToLower().Contains(kw));
        }
        if (type.HasValue)
        {
            query = query.Where(p => p.ConnectionType == type.Value);
        }

        ViewBag.Search = search;
        ViewBag.SelectedType = type;
        var plans = await query.OrderBy(p => p.ConnectionType).ThenBy(p => p.BaseCharge).ToListAsync();
        return View(plans);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePlan(
        string planName,
        ConnectionType connectionType,
        string subCategory,
        string validity,
        decimal baseCharge,
        string? callChargeDetails)
    {
        var plan = new ServicePlan
        {
            PlanName = planName.Trim(),
            ConnectionType = connectionType,
            SubCategory = string.IsNullOrWhiteSpace(subCategory) ? "Trọn Gói" : subCategory.Trim(),
            Validity = string.IsNullOrWhiteSpace(validity) ? "1 Tháng" : validity.Trim(),
            BaseCharge = Math.Max(1000m, baseCharge),
            SecurityDeposit = NexusBusinessRules.GetDefaultSecurityDeposit(connectionType),
            CallChargeDetails = callChargeDetails?.Trim() ?? "Gói cước viễn thông NEXUS TELECOM",
            IsActive = true
        };

        _db.ServicePlans.Add(plan);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Đã thêm gói cước mới: {plan.PlanName} ({NexusBusinessRules.FormatVnd(plan.BaseCharge)})";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePlan(int id, string planName, decimal baseCharge, string validity, string callChargeDetails)
    {
        var plan = await _db.ServicePlans.FindAsync(id);
        if (plan != null)
        {
            plan.PlanName = planName.Trim();
            plan.BaseCharge = Math.Max(1000m, baseCharge);
            plan.Validity = validity.Trim();
            plan.CallChargeDetails = callChargeDetails?.Trim() ?? string.Empty;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Đã cập nhật gói cước '{plan.PlanName}' thành công!";
        }
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePlan(int id)
    {
        var plan = await _db.ServicePlans.FindAsync(id);
        if (plan != null)
        {
            bool inUse = await _db.ServiceOrders.AnyAsync(o => o.ServicePlanId == id);
            if (inUse)
            {
                plan.IsActive = !plan.IsActive;
                await _db.SaveChangesAsync();
                TempData["Success"] = $"Gói cước '{plan.PlanName}' đang có hợp đồng sử dụng nên đã được chuyển sang trạng thái: {(plan.IsActive ? "Đang mở bán" : "Ngưng kinh doanh")}.";
            }
            else
            {
                _db.ServicePlans.Remove(plan);
                await _db.SaveChangesAsync();
                TempData["Success"] = $"Đã xóa gói cước '{plan.PlanName}'.";
            }
        }
        return RedirectToAction(nameof(Plans));
    }

    /// <summary>
    /// 3. Quản lý Điểm giao dịch & Mã vùng 3 số (Retail Shops)
    /// </summary>
    public async Task<IActionResult> Shops()
    {
        var shops = await _db.RetailShops.OrderBy(s => s.CityCode).ToListAsync();
        return View(shops);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateShop(string shopName, string cityName, string cityCode, string address, string contactPhone)
    {
        string normalizedCode = (cityCode ?? "028").Trim().PadLeft(3, '0');
        if (normalizedCode.Length > 3) normalizedCode = normalizedCode.Substring(0, 3);

        _db.RetailShops.Add(new RetailShop
        {
            ShopName = shopName.Trim(),
            CityName = cityName.Trim(),
            CityCode = normalizedCode,
            Address = address?.Trim() ?? string.Empty,
            ContactPhone = contactPhone?.Trim() ?? "1800 9988"
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Đã thêm Điểm giao dịch {shopName} (Mã vùng: {normalizedCode}).";
        return RedirectToAction(nameof(Shops));
    }

    /// <summary>
    /// 4. Quản lý Nhà cung cấp (Vendors) & Kho Thiết bị (Equipments)
    /// </summary>
    public async Task<IActionResult> Inventory()
    {
        ViewBag.Vendors = await _db.Vendors.OrderBy(v => v.VendorName).ToListAsync();
        var equipments = await _db.Equipments.Include(e => e.Vendor).OrderBy(e => e.EquipmentName).ToListAsync();
        return View(equipments);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateVendor(string vendorName, string contactPerson, string phone, string address)
    {
        _db.Vendors.Add(new Vendor
        {
            VendorName = vendorName.Trim(),
            ContactPerson = contactPerson?.Trim() ?? string.Empty,
            Phone = phone?.Trim() ?? string.Empty,
            Address = address?.Trim() ?? string.Empty
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Đã thêm Nhà cung cấp thiết bị: {vendorName}";
        return RedirectToAction(nameof(Inventory));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateEquipment(string equipmentName, string category, int stockQuantity, decimal unitPrice, int vendorId)
    {
        _db.Equipments.Add(new Equipment
        {
            EquipmentName = equipmentName.Trim(),
            Category = category.Trim(),
            StockQuantity = Math.Max(0, stockQuantity),
            UnitPrice = Math.Max(1000m, unitPrice),
            VendorId = vendorId
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Đã thêm thiết bị mới '{equipmentName}' vào kho.";
        return RedirectToAction(nameof(Inventory));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestockEquipment(int equipmentId, int addQuantity)
    {
        var eq = await _db.Equipments.FindAsync(equipmentId);
        if (eq != null && addQuantity > 0)
        {
            eq.StockQuantity += addQuantity;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Đã nhập thêm +{addQuantity} thiết bị '{eq.EquipmentName}'. Tồn kho mới: {eq.StockQuantity}.";
        }
        return RedirectToAction(nameof(Inventory));
    }

    /// <summary>
    /// 5. Quản lý Nhân sự & Tài khoản 4 phòng ban (Employees)
    /// </summary>
    public async Task<IActionResult> Employees()
    {
        ViewBag.Shops = await _db.RetailShops.OrderBy(s => s.CityCode).ToListAsync();
        var employees = await _db.Employees.Include(e => e.RetailShop).OrderBy(e => e.Role).ThenBy(e => e.FullName).ToListAsync();
        return View(employees);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateEmployee(
        string employeeCode,
        string fullName,
        string username,
        string password,
        UserRole role,
        string phone,
        int retailShopId)
    {
        if (await _db.Employees.AnyAsync(e => e.Username == username.Trim()))
        {
            TempData["Error"] = $"Tên đăng nhập '{username}' đã tồn tại!";
            return RedirectToAction(nameof(Employees));
        }

        int count = await _db.Employees.CountAsync() + 1;
        string prefix = role switch
        {
            UserRole.RetailEmployee => "NX-RET",
            UserRole.Technical => "NX-TEC",
            UserRole.Accounts => "NX-ACC",
            UserRole.Admin => "NX-ADM",
            _ => "KH"
        };
        string generatedCode = string.IsNullOrWhiteSpace(employeeCode) ? $"{prefix}-{count:D3}" : employeeCode.Trim();
        string assignedPwd = string.IsNullOrWhiteSpace(password) ? "123" : password.Trim();

        _db.Employees.Add(new Employee
        {
            EmployeeCode = generatedCode,
            FullName = fullName.Trim(),
            Username = username.Trim(),
            Password = assignedPwd,
            Role = role,
            Phone = phone?.Trim() ?? string.Empty,
            RetailShopId = retailShopId
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Đã cấp tài khoản Nhân viên mới: {fullName} ({generatedCode}) • Tài khoản: '{username.Trim()}' / Mật khẩu: '{assignedPwd}' • Phân quyền bộ phận: {role}.";
        return RedirectToAction(nameof(Employees));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateEmployeeRole(int id, UserRole role, string password)
    {
        var emp = await _db.Employees.FindAsync(id);
        if (emp != null)
        {
            if (emp.Username == "admin" && role != UserRole.Admin)
            {
                TempData["Error"] = "Không thể hạ quyền tài khoản Chủ Admin gốc (admin)!";
                return RedirectToAction(nameof(Employees));
            }

            emp.Role = role;
            if (!string.IsNullOrWhiteSpace(password))
            {
                emp.Password = password.Trim();
            }
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Đã cập nhật phân quyền cho '{emp.FullName}' ({emp.Username}) sang bộ phận: {role}.";
        }
        return RedirectToAction(nameof(Employees));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteEmployee(int id)
    {
        var emp = await _db.Employees.FindAsync(id);
        if (emp != null && emp.Username != "admin")
        {
            _db.Employees.Remove(emp);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Đã xóa nhân viên {emp.FullName}.";
        }
        else
        {
            TempData["Error"] = "Không thể xóa tài khoản Quản trị viên gốc (admin)!";
        }
        return RedirectToAction(nameof(Employees));
    }
}

