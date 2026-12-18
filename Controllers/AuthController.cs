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
    public IActionResult Login(string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        return View();
    }

    [HttpGet]
    public IActionResult StaffLogin() => RedirectToAction(nameof(Login));

    /// <summary>
    /// Restricted to authenticated System Administrators only (prevents unauthorized public/customer account switching)
    /// </summary>
    [HttpGet]
    [Authorize(Roles = nameof(UserRole.Admin))]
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
    public async Task<IActionResult> Login(string? username, string? password, string? returnUrl = null)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Please enter both Username / Phone Number and Password.";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        string normalizedUser = username.Trim();
        string normalizedLower = normalizedUser.ToLowerInvariant();

        // Match strictly on unique Username or unambiguous Customer Phone (never on non-unique FullName)
        var user = await _db.Employees
            .Include(e => e.RetailShop)
            .FirstOrDefaultAsync(e =>
                e.Username.ToLower() == normalizedLower ||
                (e.Role == UserRole.Customer && e.Phone == normalizedUser));

        if (user == null || !PasswordSecurity.VerifyPassword(user.Password, password))
        {
            TempData["Error"] = "Invalid Username / Phone Number or Password. Please try again.";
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
        string? fullName,
        string? phone,
        string? username,
        string? password,
        string? confirmPassword,
        int? retailShopId = null,
        string? returnUrl = null)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Please fill in Full Name, Contact Phone Number, and Password.";
            return RedirectToAction(nameof(Register), new { returnUrl });
        }

        if (password != confirmPassword)
        {
            TempData["Error"] = "Password confirmation does not match. Please try again.";
            return RedirectToAction(nameof(Register), new { returnUrl });
        }

        string cleanFullName = fullName.Trim();
        string cleanPhone = phone.Trim();

        // Use Contact Phone Number as the unique Customer Username so two customers with the same Full Name can register independently
        string cleanUsername = string.IsNullOrWhiteSpace(username) ? cleanPhone : username.Trim();
        if (cleanUsername.Length > 50)
        {
            cleanUsername = cleanUsername.Substring(0, 50);
        }

        bool exists = await _db.Employees.AnyAsync(e =>
            e.Username.ToLower() == cleanUsername.ToLower() ||
            (!string.IsNullOrEmpty(e.Phone) && e.Phone == cleanPhone));
        if (exists)
        {
            TempData["Error"] = $"An account with phone/login ID '{cleanUsername}' already exists. Please sign in instead.";
            return RedirectToAction(nameof(Register), new { returnUrl });
        }

        // Collision-safe KH-xxxx Customer ID generation based on highest existing sequence
        var existingCodes = await _db.Employees
            .Where(e => e.EmployeeCode.StartsWith("KH-"))
            .Select(e => e.EmployeeCode)
            .ToListAsync();

        int maxSerial = existingCodes
            .Select(c => int.TryParse(c.Substring(3), out int n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        int nextCustomerSerial = maxSerial + 1;
        string generatedCustomerCode = $"KH-{nextCustomerSerial:D4}";
        while (await _db.Employees.AnyAsync(e => e.EmployeeCode == generatedCustomerCode))
        {
            nextCustomerSerial++;
            generatedCustomerCode = $"KH-{nextCustomerSerial:D4}";
        }

        int? assignedShopId = null;
        if (retailShopId.HasValue && await _db.RetailShops.AnyAsync(s => s.Id == retailShopId.Value))
        {
            assignedShopId = retailShopId.Value;
        }
        else
        {
            assignedShopId = await _db.RetailShops.Select(s => (int?)s.Id).FirstOrDefaultAsync();
        }

        var newCustomer = new Employee
        {
            EmployeeCode = generatedCustomerCode,
            FullName = NexusBusinessRules.Truncate(cleanFullName, 100),
            Phone = NexusBusinessRules.Truncate(cleanPhone, 20),
            Username = NexusBusinessRules.Truncate(cleanUsername, 50),
            Password = PasswordSecurity.HashPassword(password),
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
