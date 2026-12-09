using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NexusFpt.Data;
using NexusFpt.Models;

namespace NexusFpt.Controllers;

public class AuthController : Controller
{
    private readonly NexusDbContext _db;

    public AuthController(NexusDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// 1. GIAO DIỆN ĐĂNG NHẬP CHUNG DUY NHẤT (/Auth/Login)
    /// Tự động nhận diện phân quyền:
    /// - Tài khoản Admin -> Vào trang Quản trị riêng (/Admin)
    /// - Tài khoản Nhân viên (do Admin cấp) -> Vào đúng Phòng ban (/Portal)
    /// - Tài khoản Khách hàng -> Vào trang Khách hàng (/)
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Login(string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        var allAccounts = await _db.Employees
            .Include(e => e.RetailShop)
            .OrderBy(e => e.Role)
            .ThenBy(e => e.Id)
            .ToListAsync();
        return View(allAccounts);
    }

    [HttpGet]
    public IActionResult StaffLogin() => RedirectToAction(nameof(Login));

    /// <summary>
    /// Hỗ trợ chuyển nhanh 1 chạm vào thẳng tài khoản Kỹ thuật / Kế toán / Quầy / Admin khi thuyết trình & kiểm thử
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> QuickLogin(string username = "kythuat")
    {
        var user = await _db.Employees
            .Include(e => e.RetailShop)
            .FirstOrDefaultAsync(e => e.Username == username);

        if (user == null)
        {
            return RedirectToAction(nameof(Login));
        }

        await SignInUserAsync(user);
        string roleLabel = GetVietnameseRoleName(user.Role);
        TempData["Success"] = $"Switched to account {user.FullName} • Role: {roleLabel} ({user.EmployeeCode})";

        return RedirectByRole(user.Role);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(string username, string password, string? returnUrl = null)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Please enter both Full Name / Username and Password.";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        string normalizedUser = username.Trim();
        var user = await _db.Employees
            .Include(e => e.RetailShop)
            .FirstOrDefaultAsync(e =>
                (e.Username == normalizedUser || e.FullName == normalizedUser || e.Phone == normalizedUser)
                && e.Password == password);

        if (user == null)
        {
            TempData["Error"] = "Invalid Full Name / Username or Password. Please try again.";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        await SignInUserAsync(user);

        string roleLabel = GetVietnameseRoleName(user.Role);
        TempData["Success"] = $"Signed in successfully! Welcome {user.FullName} • Role: {roleLabel} ({user.EmployeeCode})";

        if (user.Role == UserRole.Customer && !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectByRole(user.Role);
    }

    [HttpGet]
    public async Task<IActionResult> Register(string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        ViewBag.Shops = await _db.RetailShops.OrderBy(s => s.CityCode).ToListAsync();
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(
        string fullName,
        string phone,
        string? username,
        string password,
        string confirmPassword,
        int? retailShopId = null,
        string? returnUrl = null)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Please fill in Full Name and Password.";
            return RedirectToAction(nameof(Register), new { returnUrl });
        }

        if (password != confirmPassword)
        {
            TempData["Error"] = "Password confirmation does not match. Please try again.";
            return RedirectToAction(nameof(Register), new { returnUrl });
        }

        // Use Full Name directly as Username (truncated safely to 50 chars to fit DB column)
        string cleanFullName = fullName.Trim();
        string cleanUsername = string.IsNullOrWhiteSpace(username) ? cleanFullName : username.Trim();
        if (cleanUsername.Length > 50)
        {
            cleanUsername = cleanUsername.Substring(0, 50);
        }

        bool exists = await _db.Employees.AnyAsync(e => e.Username.ToLower() == cleanUsername.ToLower());
        if (exists)
        {
            TempData["Error"] = $"Account name '{cleanUsername}' already exists. Please use a different name or sign in.";
            return RedirectToAction(nameof(Register), new { returnUrl });
        }

        int customerCount = await _db.Employees.CountAsync(e => e.Role == UserRole.Customer) + 1;
        string generatedCustomerCode = $"KH-{customerCount:D4}";

        int? assignedShopId = retailShopId ?? await _db.RetailShops.Select(s => (int?)s.Id).FirstOrDefaultAsync();

        var newCustomer = new Employee
        {
            EmployeeCode = generatedCustomerCode,
            FullName = cleanFullName,
            Phone = phone?.Trim() ?? string.Empty,
            Username = cleanUsername,
            Password = password,
            Role = UserRole.Customer,
            RetailShopId = assignedShopId
        };

        _db.Employees.Add(newCustomer);
        await _db.SaveChangesAsync();

        await _db.Entry(newCustomer).Reference(e => e.RetailShop).LoadAsync();
        await SignInUserAsync(newCustomer);

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            TempData["Success"] = $"Customer Account ({newCustomer.EmployeeCode}) registered! Please complete Step 2: Enter installation address.";
            return Redirect(returnUrl);
        }

        TempData["Success"] = $"Customer Account registered successfully! Customer ID: {newCustomer.EmployeeCode}. You are now signed in.";
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Success"] = "You have been signed out safely.";
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        TempData["Error"] = "Security Access Control: Your account does not have permission to access this area.";
        if (User.Identity?.IsAuthenticated == true)
        {
            if (User.IsInRole(nameof(UserRole.Admin)))
            {
                return RedirectToAction("Index", "Admin");
            }
            if (User.IsInRole(nameof(UserRole.Customer)))
            {
                return RedirectToAction("Index", "Home");
            }
            return RedirectToAction("Index", "Portal");
        }
        return RedirectToAction(nameof(Login));
    }

    private async Task SignInUserAsync(Employee user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new("Username", user.Username),
            new("EmployeeCode", user.EmployeeCode),
            new(ClaimTypes.MobilePhone, user.Phone ?? string.Empty),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("ShopName", user.RetailShop?.ShopName ?? "NEXUS Telecom")
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
    }

    private IActionResult RedirectByRole(UserRole role)
    {
        return role switch
        {
            UserRole.Admin => RedirectToAction("Index", "Admin"),
            UserRole.Customer => RedirectToAction("Index", "Home"),
            UserRole.RetailEmployee => RedirectToAction("Index", "Portal", new { tab = "retail" }),
            UserRole.Technical => RedirectToAction("Index", "Portal", new { tab = "technical" }),
            UserRole.Accounts => RedirectToAction("Index", "Portal", new { tab = "accounts" }),
            _ => RedirectToAction("Index", "Home")
        };
    }

    public static string GetVietnameseRoleName(UserRole role) => role switch
    {
        UserRole.Customer => "Customer",
        UserRole.RetailEmployee => "Retail Store Employee",
        UserRole.Technical => "Technical Staff",
        UserRole.Accounts => "Accounts Department",
        UserRole.Admin => "System Administrator",
        _ => role.ToString()
    };
}
