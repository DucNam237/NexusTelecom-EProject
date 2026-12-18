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
    public async Task<IActionResult> Login(string? username, string? password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Please enter both Admin Username and Password.";
            return View();
        }

        string cleanUsername = username.Trim().ToLowerInvariant();
        var admin = await _db.Employees
            .Include(e => e.RetailShop)
            .FirstOrDefaultAsync(e => e.Username.ToLower() == cleanUsername && e.Role == UserRole.Admin);

        if (admin == null || !PasswordSecurity.VerifyPassword(admin.Password, password))
        {
            TempData["Error"] = "Invalid Admin credentials or insufficient privileges!";
            return View();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, admin.Id.ToString()),
            new(ClaimTypes.Name, admin.FullName),
            new("Username", admin.Username),
            new("EmployeeCode", admin.EmployeeCode),
            new(ClaimTypes.Role, admin.Role.ToString()),
            new("ShopName", admin.RetailShop?.ShopName ?? "NEXUS Central Headquarters")
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));

        TempData["Success"] = $"Welcome Administrator {admin.FullName} to NEXUS Admin Control Center!";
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
        string? planName,
        ConnectionType connectionType,
        string? subCategory,
        string? validity,
        decimal baseCharge,
        string? callChargeDetails)
    {
        if (string.IsNullOrWhiteSpace(planName))
        {
            TempData["Error"] = "Please enter a valid Service Plan Name.";
            return RedirectToAction(nameof(Plans));
        }

        var plan = new ServicePlan
        {
            PlanName = NexusBusinessRules.Truncate(planName, 120),
            ConnectionType = connectionType,
            SubCategory = string.IsNullOrWhiteSpace(subCategory) ? "Unlimited" : NexusBusinessRules.Truncate(subCategory, 80),
            Validity = string.IsNullOrWhiteSpace(validity) ? "1 Month" : NexusBusinessRules.Truncate(validity, 50),
            BaseCharge = Math.Max(1000m, baseCharge),
            SecurityDeposit = NexusBusinessRules.GetDefaultSecurityDeposit(connectionType),
            CallChargeDetails = string.IsNullOrWhiteSpace(callChargeDetails) ? "NEXUS TELECOM Standard Plan" : NexusBusinessRules.Truncate(callChargeDetails, 300),
            IsActive = true
        };

        _db.ServicePlans.Add(plan);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added new service plan: {plan.PlanName} ({NexusBusinessRules.FormatVnd(plan.BaseCharge)})";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePlan(int id, string? planName, decimal baseCharge, string? validity, string? callChargeDetails)
    {
        var plan = await _db.ServicePlans.FindAsync(id);
        if (plan != null)
        {
            if (string.IsNullOrWhiteSpace(planName))
            {
                TempData["Error"] = "Plan Name cannot be empty.";
                return RedirectToAction(nameof(Plans));
            }
            plan.PlanName = NexusBusinessRules.Truncate(planName, 120);
            plan.BaseCharge = Math.Max(1000m, baseCharge);
            plan.Validity = string.IsNullOrWhiteSpace(validity) ? plan.Validity : NexusBusinessRules.Truncate(validity, 50);
            plan.CallChargeDetails = NexusBusinessRules.Truncate(callChargeDetails, 300);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Updated service plan '{plan.PlanName}' successfully!";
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
                TempData["Success"] = $"Plan '{plan.PlanName}' has existing orders, so its visibility was toggled to: {(plan.IsActive ? "Active" : "Hidden")}.";
            }
            else
            {
                _db.ServicePlans.Remove(plan);
                await _db.SaveChangesAsync();
                TempData["Success"] = $"Deleted service plan '{plan.PlanName}'.";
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
    public async Task<IActionResult> CreateShop(string? shopName, string? cityName, string? cityCode, string? address, string? contactPhone)
    {
        if (string.IsNullOrWhiteSpace(shopName) || string.IsNullOrWhiteSpace(cityName))
        {
            TempData["Error"] = "Please enter both Retail Outlet Name and Province/City.";
            return RedirectToAction(nameof(Shops));
        }

        string normalizedCode = (string.IsNullOrWhiteSpace(cityCode) ? "028" : cityCode.Trim()).PadLeft(3, '0');
        if (normalizedCode.Length > 3) normalizedCode = normalizedCode.Substring(0, 3);

        _db.RetailShops.Add(new RetailShop
        {
            ShopName = NexusBusinessRules.Truncate(shopName, 100),
            CityName = NexusBusinessRules.Truncate(cityName, 50),
            CityCode = normalizedCode,
            Address = NexusBusinessRules.Truncate(address, 200),
            ContactPhone = string.IsNullOrWhiteSpace(contactPhone) ? "1800 9988" : NexusBusinessRules.Truncate(contactPhone, 20)
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added new Retail Outlet '{shopName.Trim()}' (City Code: {normalizedCode}).";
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
    public async Task<IActionResult> CreateVendor(string? vendorName, string? contactPerson, string? phone, string? address)
    {
        if (string.IsNullOrWhiteSpace(vendorName))
        {
            TempData["Error"] = "Please enter Vendor Company Name.";
            return RedirectToAction(nameof(Inventory));
        }

        _db.Vendors.Add(new Vendor
        {
            VendorName = NexusBusinessRules.Truncate(vendorName, 100),
            ContactPerson = NexusBusinessRules.Truncate(contactPerson, 100),
            Phone = NexusBusinessRules.Truncate(phone, 20),
            Address = NexusBusinessRules.Truncate(address, 200)
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Registered hardware vendor: {vendorName.Trim()}.";
        return RedirectToAction(nameof(Inventory));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateEquipment(string? equipmentName, string? category, int stockQuantity, decimal unitPrice, int vendorId)
    {
        if (string.IsNullOrWhiteSpace(equipmentName))
        {
            TempData["Error"] = "Please enter Equipment Name.";
            return RedirectToAction(nameof(Inventory));
        }

        if (!await _db.Vendors.AnyAsync(v => v.Id == vendorId))
        {
            TempData["Error"] = "Selected hardware vendor not found.";
            return RedirectToAction(nameof(Inventory));
        }

        string cleanEquipName = NexusBusinessRules.Truncate(equipmentName, 100);
        _db.Equipments.Add(new Equipment
        {
            EquipmentName = cleanEquipName,
            Category = string.IsNullOrWhiteSpace(category) ? "Modem" : NexusBusinessRules.Truncate(category, 50),
            StockQuantity = Math.Max(0, stockQuantity),
            UnitPrice = Math.Max(1000m, unitPrice),
            VendorId = vendorId
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added new equipment '{cleanEquipName}' to inventory.";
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
            TempData["Success"] = $"Restocked +{addQuantity} units for '{eq.EquipmentName}'. New stock level: {eq.StockQuantity}.";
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
        string? employeeCode,
        string? fullName,
        string? username,
        string? password,
        UserRole role,
        string? phone,
        int retailShopId)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(username))
        {
            TempData["Error"] = "Please enter both Employee Full Name and Username.";
            return RedirectToAction(nameof(Employees));
        }

        string cleanUsername = NexusBusinessRules.Truncate(username, 50);
        if (await _db.Employees.AnyAsync(e => e.Username.ToLower() == cleanUsername.ToLower()))
        {
            TempData["Error"] = $"Username '{cleanUsername}' already exists!";
            return RedirectToAction(nameof(Employees));
        }

        if (!await _db.RetailShops.AnyAsync(s => s.Id == retailShopId))
        {
            TempData["Error"] = "Selected Retail Outlet does not exist.";
            return RedirectToAction(nameof(Employees));
        }

        string prefix = role switch
        {
            UserRole.RetailEmployee => "NX-RET",
            UserRole.Technical => "NX-TEC",
            UserRole.Accounts => "NX-ACC",
            UserRole.Admin => "NX-ADM",
            _ => "KH"
        };

        string generatedCode;
        if (!string.IsNullOrWhiteSpace(employeeCode))
        {
            generatedCode = employeeCode.Trim();
            if (await _db.Employees.AnyAsync(e => e.EmployeeCode == generatedCode))
            {
                TempData["Error"] = $"Employee Code '{generatedCode}' already exists!";
                return RedirectToAction(nameof(Employees));
            }
        }
        else
        {
            var existingCodes = await _db.Employees
                .Where(e => e.EmployeeCode.StartsWith(prefix + "-"))
                .Select(e => e.EmployeeCode)
                .ToListAsync();

            int maxNum = existingCodes
                .Select(c => int.TryParse(c.Substring(prefix.Length + 1), out int n) ? n : 0)
                .DefaultIfEmpty(0)
                .Max();

            int nextNum = maxNum + 1;
            generatedCode = $"{prefix}-{nextNum:D3}";
            while (await _db.Employees.AnyAsync(e => e.EmployeeCode == generatedCode))
            {
                nextNum++;
                generatedCode = $"{prefix}-{nextNum:D3}";
            }
        }

        string assignedPwd = string.IsNullOrWhiteSpace(password) ? "123" : password.Trim();

        _db.Employees.Add(new Employee
        {
            EmployeeCode = NexusBusinessRules.Truncate(generatedCode, 50),
            FullName = NexusBusinessRules.Truncate(fullName, 100),
            Username = cleanUsername,
            Password = PasswordSecurity.HashPassword(assignedPwd),
            Role = role,
            Phone = NexusBusinessRules.Truncate(phone, 20),
            RetailShopId = retailShopId
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Provisioned new staff account: {fullName.Trim()} ({generatedCode}) • Department Role: {role}.";
        return RedirectToAction(nameof(Employees));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateEmployeeRole(int id, UserRole role, string? password)
    {
        var emp = await _db.Employees.FindAsync(id);
        if (emp != null)
        {
            if (emp.Username == "admin" && role != UserRole.Admin)
            {
                TempData["Error"] = "Cannot downgrade the root Admin account role (admin)!";
                return RedirectToAction(nameof(Employees));
            }

            if (emp.Username != "admin")
            {
                emp.Role = role;
            }

            bool pwdChanged = false;
            if (!string.IsNullOrWhiteSpace(password))
            {
                emp.Password = PasswordSecurity.HashPassword(password.Trim());
                pwdChanged = true;
            }

            await _db.SaveChangesAsync();
            TempData["Success"] = pwdChanged
                ? $"Updated role ({emp.Role}) and password for '{emp.FullName}'."
                : $"Updated department role for '{emp.FullName}' to {emp.Role}.";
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
            TempData["Success"] = $"Removed account for {emp.FullName} ({emp.EmployeeCode}).";
        }
        else
        {
            TempData["Error"] = "Cannot delete the root System Administrator account (admin)!";
        }
        return RedirectToAction(nameof(Employees));
    }
}

