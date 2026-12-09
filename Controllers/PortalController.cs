using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NexusFpt.Data;
using NexusFpt.Models;
using NexusFpt.Services;

namespace NexusFpt.Controllers;

[Authorize(Roles = "Admin,RetailEmployee,Technical,Accounts")]
public class PortalController : Controller
{
    private readonly NexusDbContext _db;

    public PortalController(NexusDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index(string? tab)
    {
        string roleStr = User.FindFirstValue(ClaimTypes.Role) ?? nameof(UserRole.Admin);
        Enum.TryParse<UserRole>(roleStr, out var currentRole);

        string allowedDefaultTab = currentRole switch
        {
            UserRole.Technical => "technical",
            UserRole.Accounts => "accounts",
            _ => "retail"
        };

        if (string.IsNullOrWhiteSpace(tab) || tab == "admin")
        {
            tab = allowedDefaultTab;
        }
        else if (currentRole != UserRole.Admin && tab != allowedDefaultTab)
        {
            TempData["Error"] = $"Role Access Control: '{currentRole}' staff can only access their assigned department workspace.";
            tab = allowedDefaultTab;
        }

        var vm = new PortalDashboardViewModel
        {
            CurrentUserFullName = User.Identity?.Name ?? "NEXUS Operator",
            CurrentRole = currentRole,
            ActiveTab = tab,
            Orders = await _db.ServiceOrders
                .Include(o => o.ServicePlan)
                .Include(o => o.RetailShop)
                .Include(o => o.ConnectionAccount)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync(),
            Accounts = await _db.ConnectionAccounts
                .Include(a => a.ServiceOrder)
                    .ThenInclude(o => o!.ServicePlan)
                .Include(a => a.ServiceOrder)
                    .ThenInclude(o => o!.RetailShop)
                .Include(a => a.Equipment)
                .Include(a => a.Bills)
                .OrderByDescending(a => a.ActivatedDate)
                .ToListAsync(),
            Bills = await _db.Bills
                .Include(b => b.ConnectionAccount)
                    .ThenInclude(a => a!.ServiceOrder)
                        .ThenInclude(o => o!.ServicePlan)
                .OrderByDescending(b => b.GeneratedDate)
                .ToListAsync(),
            Plans = await _db.ServicePlans.OrderBy(p => p.ConnectionType).ThenBy(p => p.BaseCharge).ToListAsync(),
            Shops = await _db.RetailShops.OrderBy(s => s.CityCode).ToListAsync(),
            Equipments = await _db.Equipments.Include(e => e.Vendor).OrderBy(e => e.EquipmentName).ToListAsync(),
            Vendors = await _db.Vendors.OrderBy(v => v.VendorName).ToListAsync(),
            Employees = await _db.Employees.Include(e => e.RetailShop).OrderBy(e => e.Role).ToListAsync(),
            Feedbacks = await _db.CustomerFeedbacks.OrderByDescending(f => f.CreatedAt).ToListAsync()
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,RetailEmployee")]
    public async Task<IActionResult> CreateOrderAtRetail(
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
        var plan = await _db.ServicePlans.FindAsync(servicePlanId);
        if (plan == null)
        {
            TempData["Error"] = "Selected service plan not found.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        var shop = await _db.RetailShops.FindAsync(retailShopId);
        var infraCheck = NexusBusinessRules.CheckRegionalInfrastructure(
            shop,
            installationAddress.Trim(),
            plan.ConnectionType,
            hasExistingLandline);

        int nextSerial = await _db.ServiceOrders.CountAsync() + 1;
        string orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextSerial);
        while (await _db.ServiceOrders.AnyAsync(o => o.OrderCode == orderCode))
        {
            nextSerial++;
            orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextSerial);
        }

        var order = new ServiceOrder
        {
            OrderCode = orderCode,
            CustomerName = customerName.Trim(),
            Phone = phone.Trim(),
            Email = email?.Trim() ?? string.Empty,
            InstallationAddress = installationAddress.Trim(),
            AddressProofNumber = string.IsNullOrWhiteSpace(addressProofNumber) ? "ID-RETAIL-HUB" : addressProofNumber.Trim(),
            ServicePlanId = servicePlanId,
            RetailShopId = retailShopId,
            NumberOfConnections = Math.Max(1, numberOfConnections),
            HasExistingLandline = hasExistingLandline,
            Status = infraCheck.IsEligible ? OrderStatus.Feasible : OrderStatus.NotFeasible,
            TechnicalNote = infraCheck.IsEligible
                ? $"[WALK-IN CONFIRMED & FORWARDED TO TECHNICAL] {infraCheck.TechnicalSummary}"
                : infraCheck.TechnicalSummary,
            OrderDate = DateTime.Now
        };

        _db.ServiceOrders.Add(order);
        await _db.SaveChangesAsync();

        TempData["Success"] = infraCheck.IsEligible
            ? $"Walk-in Order created & forwarded directly to Technical Staff • Order ID: {order.OrderCode}"
            : $"Walk-in Order {order.OrderCode} marked Not Feasible — region lacks infrastructure.";
        return RedirectToAction(nameof(Index), new { tab = "retail" });
    }

    /// <summary>
    /// Retail Staff calls customer to confirm an auto-verified eligible order, then forwards it to Technical Staff
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,RetailEmployee")]
    public async Task<IActionResult> ConfirmAndForwardToTechnical(int orderId, string? staffCallNote)
    {
        var order = await _db.ServiceOrders.FindAsync(orderId);
        if (order == null)
        {
            TempData["Error"] = "Service order not found.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        string staffName = User.Identity?.Name ?? "Retail Staff";
        string noteText = string.IsNullOrWhiteSpace(staffCallNote)
            ? "Customer confirmed plan, installation address, and appointment by phone."
            : staffCallNote.Trim();

        order.Status = OrderStatus.Feasible;
        order.TechnicalNote = $"[PHONE CONFIRMED BY {staffName} -> FORWARDED TO TECHNICAL] {noteText}";
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Phone confirmation completed for Order {order.OrderCode} ({order.CustomerName})! Forwarded to Technical Department for Modem installation & 16-digit Account activation.";
        return RedirectToAction(nameof(Index), new { tab = "retail" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,RetailEmployee")]
    public async Task<IActionResult> RejectUnconfirmedOrder(int orderId, string? staffCallNote)
    {
        var order = await _db.ServiceOrders.FindAsync(orderId);
        if (order != null)
        {
            order.Status = OrderStatus.NotFeasible;
            order.TechnicalNote = string.IsNullOrWhiteSpace(staffCallNote)
                ? "[STAFF CALL CANCELED] Customer could not be reached or declined installation during confirmation call."
                : $"[STAFF CALL CANCELED] {staffCallNote.Trim()}";
            await _db.SaveChangesAsync();
            TempData["Error"] = $"Order {order.OrderCode} has been marked canceled / not feasible.";
        }
        return RedirectToAction(nameof(Index), new { tab = "retail" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> UpdateFeasibility(int orderId, bool isFeasible, string? technicalNote)
    {
        var order = await _db.ServiceOrders.FindAsync(orderId);
        if (order == null)
        {
            TempData["Error"] = "Service order not found.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        order.Status = isFeasible ? OrderStatus.Feasible : OrderStatus.NotFeasible;
        order.TechnicalNote = string.IsNullOrWhiteSpace(technicalNote)
            ? (isFeasible ? "Infrastructure meets technical feasibility standards, ready for activation." : "Exceeds allowable cable distance or distribution port is full.")
            : technicalNote.Trim();

        await _db.SaveChangesAsync();

        TempData["Success"] = $"Updated feasibility status for Order {order.OrderCode}: {(isFeasible ? "FEASIBLE" : "NOT FEASIBLE")}.";
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> ActivateConnection(int orderId, int equipmentId)
    {
        var order = await _db.ServiceOrders
            .Include(o => o.ServicePlan)
            .Include(o => o.RetailShop)
            .Include(o => o.ConnectionAccount)
            .FirstOrDefaultAsync(o => o.Id == orderId);

        if (order == null || order.ServicePlan == null)
        {
            TempData["Error"] = "Valid service order not found.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        if (order.ConnectionAccount != null)
        {
            TempData["Error"] = $"Order {order.OrderCode} is already activated with Account ID {order.ConnectionAccount.AccountCode}.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        var equipment = await _db.Equipments.FindAsync(equipmentId);
        if (equipment != null && equipment.StockQuantity > 0)
        {
            equipment.StockQuantity -= 1;
        }

        int nextAccSerial = await _db.ConnectionAccounts.CountAsync() + 1;
        string cityCode = order.RetailShop?.CityCode ?? "028";
        string accountCode = NexusBusinessRules.GenerateAccountCode(order.ServicePlan.ConnectionType, cityCode, nextAccSerial);

        while (await _db.ConnectionAccounts.AnyAsync(a => a.AccountCode == accountCode))
        {
            nextAccSerial++;
            accountCode = NexusBusinessRules.GenerateAccountCode(order.ServicePlan.ConnectionType, cityCode, nextAccSerial);
        }

        decimal discountPercent = NexusBusinessRules.CalculateBulkDiscountPercent(order.NumberOfConnections);

        var newAccount = new ConnectionAccount
        {
            AccountCode = accountCode,
            CustomerPin = NexusBusinessRules.GenerateCustomerPin(nextAccSerial),
            ServiceOrderId = order.Id,
            EquipmentId = equipment?.Id,
            Status = ConnectionStatus.Active,
            ActivatedDate = DateTime.Now,
            DiscountPercent = discountPercent
        };

        order.Status = OrderStatus.Connected;
        order.TechnicalNote = $"Connection activated & hardware assigned ({equipment?.EquipmentName ?? "NEXUS Gateway"}).";

        _db.ConnectionAccounts.Add(newAccount);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Connection Activated • 16-Char Account ID: {accountCode} (Bulk Discount: {discountPercent}%)";
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> ChangeConnectionStatus(int accountId, ConnectionStatus newStatus)
    {
        var account = await _db.ConnectionAccounts
            .Include(a => a.ServiceOrder)
                .ThenInclude(o => o!.ServicePlan)
            .FirstOrDefaultAsync(a => a.Id == accountId);

        if (account != null)
        {
            account.Status = newStatus;

            if (newStatus == ConnectionStatus.PermanentlyInactive && account.ServiceOrder?.ServicePlan != null)
            {
                var order = account.ServiceOrder;
                var plan = order.ServicePlan;
                int qty = Math.Max(1, order.NumberOfConnections);
                decimal grossDeposit = plan.SecurityDeposit * qty;
                decimal refundAmount = Math.Round(grossDeposit * (1m - account.DiscountPercent / 100m), 0);

                order.TechnicalNote = $"[PERMANENT DISCONNECTION] Connection terminated on {DateTime.Now:dd/MM/yyyy}. Security Deposit Refundable to customer: {NexusBusinessRules.FormatVnd(refundAmount)}.";
                await _db.SaveChangesAsync();

                TempData["Success"] = $"Changed Account {account.AccountCode} to Permanently Inactive • Security Deposit Refund due to customer: {NexusBusinessRules.FormatVnd(refundAmount)}.";
                return RedirectToAction(nameof(Index), new { tab = "technical" });
            }

            await _db.SaveChangesAsync();
            TempData["Success"] = $"Changed status of Account {account.AccountCode} to {newStatus}.";
        }
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    /// <summary>
    /// Technical Staff maintains equipment / product details & stock (per NEXUS Specification)
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> TechCreateEquipment(string equipmentName, string category, int stockQuantity, decimal unitPrice, int vendorId)
    {
        if (string.IsNullOrWhiteSpace(equipmentName))
        {
            TempData["Error"] = "Please enter an equipment name.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        _db.Equipments.Add(new Equipment
        {
            EquipmentName = equipmentName.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "Modem" : category.Trim(),
            StockQuantity = Math.Max(0, stockQuantity),
            UnitPrice = Math.Max(1000m, unitPrice),
            VendorId = vendorId
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Technical Department added new equipment '{equipmentName.Trim()}' (Stock: {Math.Max(0, stockQuantity)}).";
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> TechUpdateEquipment(int equipmentId, string equipmentName, string category, decimal unitPrice, int stockQuantity)
    {
        var eq = await _db.Equipments.FindAsync(equipmentId);
        if (eq != null)
        {
            if (!string.IsNullOrWhiteSpace(equipmentName)) eq.EquipmentName = equipmentName.Trim();
            if (!string.IsNullOrWhiteSpace(category)) eq.Category = category.Trim();
            eq.UnitPrice = Math.Max(1000m, unitPrice);
            eq.StockQuantity = Math.Max(0, stockQuantity);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Updated equipment '{eq.EquipmentName}' — Price: {NexusBusinessRules.FormatVnd(eq.UnitPrice)} • Stock: {eq.StockQuantity}.";
        }
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> TechRestockEquipment(int equipmentId, int addQuantity)
    {
        var eq = await _db.Equipments.FindAsync(equipmentId);
        if (eq != null && addQuantity > 0)
        {
            eq.StockQuantity += addQuantity;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Restocked +{addQuantity} units for '{eq.EquipmentName}'. Current stock: {eq.StockQuantity}.";
        }
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Accounts")]
    public async Task<IActionResult> GenerateBill(
        int connectionAccountId,
        string billingMonth,
        bool includeSecurityDeposit = false,
        decimal usageOrCallCharges = 0m,
        decimal equipmentReplacementCharge = 0m)
    {
        var account = await _db.ConnectionAccounts
            .Include(a => a.ServiceOrder)
                .ThenInclude(o => o!.ServicePlan)
            .FirstOrDefaultAsync(a => a.Id == connectionAccountId);

        if (account?.ServiceOrder?.ServicePlan == null)
        {
            TempData["Error"] = "Connection account not found for billing.";
            return RedirectToAction(nameof(Index), new { tab = "accounts" });
        }

        var bill = NexusBusinessRules.CalculateBill(
            account,
            string.IsNullOrWhiteSpace(billingMonth) ? DateTime.Now.ToString("MM/yyyy") : billingMonth.Trim(),
            includeSecurityDeposit,
            Math.Max(0m, usageOrCallCharges),
            Math.Max(0m, equipmentReplacementCharge));
        bill.BillNumber = $"NX-INV-{DateTime.Now:yyMM}-{Random.Shared.Next(100, 999)}";

        _db.Bills.Add(bill);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Generated Invoice {bill.BillNumber} for Account {account.AccountCode} • Total Amount: {NexusBusinessRules.FormatVnd(bill.TotalAmount)}";
        return RedirectToAction(nameof(Index), new { tab = "accounts" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,RetailEmployee,Accounts")]
    public async Task<IActionResult> PayBill(int billId, string paymentChannel, string returnTab = "accounts", decimal? paidAmount = null)
    {
        var bill = await _db.Bills
            .Include(b => b.ConnectionAccount)
            .FirstOrDefaultAsync(b => b.Id == billId);

        if (bill != null)
        {
            decimal remainingDue = bill.DueAmount;
            decimal amountToPay = (paidAmount.HasValue && paidAmount.Value > 0m)
                ? Math.Min(remainingDue, paidAmount.Value)
                : remainingDue;

            bill.PaidAmount = Math.Min(bill.TotalAmount, bill.PaidAmount + amountToPay);
            bill.PaidDate = DateTime.Now;
            bill.PaymentChannel = string.IsNullOrWhiteSpace(paymentChannel) ? "NEXUS Retail Outlet" : paymentChannel;
            await _db.SaveChangesAsync();

            string statusSummary = bill.IsPaid
                ? "PAID IN FULL"
                : $"PARTIAL PAYMENT • Remaining Due: {NexusBusinessRules.FormatVnd(bill.DueAmount)}";

            TempData["Success"] = $"Recorded payment of {NexusBusinessRules.FormatVnd(amountToPay)} for Invoice {bill.BillNumber} via {bill.PaymentChannel} ({statusSummary}).";
        }

        return RedirectToAction(nameof(Index), new { tab = returnTab });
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

        TempData["Success"] = $"Đã niêm yết gói cước mới: {plan.PlanName} ({NexusBusinessRules.FormatVnd(plan.BaseCharge)} • Cọc {NexusBusinessRules.FormatVnd(plan.SecurityDeposit)})";
        return RedirectToAction(nameof(Index), new { tab = "admin" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRetailShop(string shopName, string cityName, string cityCode, string address, string contactPhone)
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

        TempData["Success"] = $"Đã khai trương điểm giao dịch {shopName} (Mã vùng: {normalizedCode}).";
        return RedirectToAction(nameof(Index), new { tab = "admin" });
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
            TempData["Success"] = $"Đã bổ sung +{addQuantity} thiết bị '{eq.EquipmentName}'. Tồn kho hiện tại: {eq.StockQuantity}.";
        }
        return RedirectToAction(nameof(Index), new { tab = "admin" });
    }
}
