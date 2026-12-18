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
            Plans = await _db.ServicePlans.Where(p => p.IsActive).OrderBy(p => p.ConnectionType).ThenBy(p => p.BaseCharge).ToListAsync(),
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
        if (string.IsNullOrWhiteSpace(customerName) || string.IsNullOrWhiteSpace(phone) || string.IsNullOrWhiteSpace(installationAddress))
        {
            TempData["Error"] = "Please enter Customer Name, Contact Phone, and Installation Address.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        var plan = await _db.ServicePlans.FindAsync(servicePlanId);
        if (plan == null || !plan.IsActive)
        {
            TempData["Error"] = "Selected service plan is invalid or currently unavailable.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        var shop = await _db.RetailShops.FindAsync(retailShopId);
        if (shop == null)
        {
            TempData["Error"] = "Selected Retail Outlet not found.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        string cleanCustomer = NexusBusinessRules.Truncate(customerName, 100);
        string cleanPhone = NexusBusinessRules.Truncate(phone, 20);
        string cleanAddress = NexusBusinessRules.Truncate(installationAddress, 250);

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
        int nextSerial = maxOrderSerial + 1;
        string orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextSerial);
        while (await _db.ServiceOrders.AnyAsync(o => o.OrderCode == orderCode))
        {
            nextSerial++;
            orderCode = NexusBusinessRules.GenerateOrderCode(plan.ConnectionType, nextSerial);
        }

        string rawNote = infraCheck.IsEligible
            ? $"[WALK-IN CONFIRMED & FORWARDED TO TECHNICAL] {infraCheck.TechnicalSummary}"
            : infraCheck.TechnicalSummary;

        var order = new ServiceOrder
        {
            OrderCode = orderCode,
            CustomerName = cleanCustomer,
            Phone = cleanPhone,
            Email = NexusBusinessRules.Truncate(email, 100),
            InstallationAddress = cleanAddress,
            AddressProofNumber = string.IsNullOrWhiteSpace(addressProofNumber) ? "ID-RETAIL-HUB" : NexusBusinessRules.Truncate(addressProofNumber, 100),
            ServicePlanId = servicePlanId,
            RetailShopId = retailShopId,
            NumberOfConnections = Math.Clamp(numberOfConnections, 1, 500),
            HasExistingLandline = hasExistingLandline,
            Status = infraCheck.IsEligible ? OrderStatus.Feasible : OrderStatus.NotFeasible,
            TechnicalNote = NexusBusinessRules.Truncate(rawNote, 300),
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
        var order = await _db.ServiceOrders
            .Include(o => o.ConnectionAccount)
            .FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null)
        {
            TempData["Error"] = "Service order not found.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        if (order.Status == OrderStatus.Connected || order.ConnectionAccount != null)
        {
            TempData["Error"] = $"Order {order.OrderCode} is already activated (Connected) and cannot be modified.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        string staffName = User.Identity?.Name ?? "Retail Staff";
        string noteText = string.IsNullOrWhiteSpace(staffCallNote)
            ? "Customer confirmed plan, installation address, and appointment by phone."
            : staffCallNote.Trim();

        order.Status = OrderStatus.Feasible;
        order.TechnicalNote = NexusBusinessRules.Truncate($"[PHONE CONFIRMED BY {staffName} -> FORWARDED TO TECHNICAL] {noteText}", 300);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Phone confirmation completed for Order {order.OrderCode} ({order.CustomerName})! Forwarded to Technical Department for Modem installation & 16-digit Account activation.";
        return RedirectToAction(nameof(Index), new { tab = "retail" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,RetailEmployee")]
    public async Task<IActionResult> RejectUnconfirmedOrder(int orderId, string? staffCallNote)
    {
        var order = await _db.ServiceOrders
            .Include(o => o.ConnectionAccount)
            .FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null)
        {
            TempData["Error"] = "Service order not found.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        if (order.Status == OrderStatus.Connected || order.ConnectionAccount != null)
        {
            TempData["Error"] = $"Order {order.OrderCode} is already activated (Connected) and cannot be canceled.";
            return RedirectToAction(nameof(Index), new { tab = "retail" });
        }

        order.Status = OrderStatus.NotFeasible;
        string rawRejectNote = string.IsNullOrWhiteSpace(staffCallNote)
            ? "[STAFF CALL CANCELED] Customer could not be reached or declined installation during confirmation call."
            : $"[STAFF CALL CANCELED] {staffCallNote.Trim()}";
        order.TechnicalNote = NexusBusinessRules.Truncate(rawRejectNote, 300);
        await _db.SaveChangesAsync();
        TempData["Error"] = $"Order {order.OrderCode} has been marked canceled / not feasible.";

        return RedirectToAction(nameof(Index), new { tab = "retail" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> UpdateFeasibility(int orderId, bool isFeasible, string? technicalNote)
    {
        var order = await _db.ServiceOrders
            .Include(o => o.ConnectionAccount)
            .FirstOrDefaultAsync(o => o.Id == orderId);
        if (order == null)
        {
            TempData["Error"] = "Service order not found.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        if (order.Status == OrderStatus.Connected || order.ConnectionAccount != null)
        {
            TempData["Error"] = $"Order {order.OrderCode} is already Connected and cannot change feasibility status.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        order.Status = isFeasible ? OrderStatus.Feasible : OrderStatus.NotFeasible;
        string rawSurveyNote = string.IsNullOrWhiteSpace(technicalNote)
            ? (isFeasible ? "Infrastructure meets technical feasibility standards, ready for activation." : "Exceeds allowable cable distance or distribution port is full.")
            : technicalNote.Trim();
        order.TechnicalNote = NexusBusinessRules.Truncate(rawSurveyNote, 300);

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

        if (order.ConnectionAccount != null || order.Status == OrderStatus.Connected)
        {
            TempData["Error"] = $"Order {order.OrderCode} is already activated with Account ID {order.ConnectionAccount?.AccountCode}.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        if (order.Status != OrderStatus.Feasible)
        {
            TempData["Error"] = $"Order {order.OrderCode} must pass feasibility/confirmation (Status: Feasible) before activation. Current status: {order.Status}.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        int requiredEquipmentQty = Math.Max(1, order.NumberOfConnections);
        var equipment = await _db.Equipments.FindAsync(equipmentId);
        if (equipment == null)
        {
            TempData["Error"] = "Please select a valid hardware equipment model.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        if (equipment.StockQuantity < requiredEquipmentQty)
        {
            TempData["Error"] = $"Insufficient hardware stock for '{equipment.EquipmentName}': required {requiredEquipmentQty} unit(s), only {equipment.StockQuantity} unit(s) remaining in stock. Please restock first.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        equipment.StockQuantity -= requiredEquipmentQty;

        var existingAccCodes = await _db.ConnectionAccounts.Select(a => a.AccountCode).ToListAsync();
        int maxAccSerial = existingAccCodes
            .Select(c => c.Length > 4 && int.TryParse(c.Substring(4), out int n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        int nextAccSerial = maxAccSerial + 1;
        string cityCode = order.RetailShop?.CityCode ?? "028";
        string accountCode = NexusBusinessRules.GenerateAccountCode(order.ServicePlan.ConnectionType, cityCode, nextAccSerial);

        while (await _db.ConnectionAccounts.AnyAsync(a => a.AccountCode == accountCode))
        {
            nextAccSerial++;
            accountCode = NexusBusinessRules.GenerateAccountCode(order.ServicePlan.ConnectionType, cityCode, nextAccSerial);
        }

        string customerPin = NexusBusinessRules.GenerateCustomerPin(nextAccSerial);
        while (await _db.ConnectionAccounts.AnyAsync(a => a.CustomerPin == customerPin))
        {
            nextAccSerial++;
            customerPin = NexusBusinessRules.GenerateCustomerPin(nextAccSerial);
        }

        decimal discountPercent = NexusBusinessRules.CalculateBulkDiscountPercent(order.NumberOfConnections);

        var newAccount = new ConnectionAccount
        {
            AccountCode = accountCode,
            CustomerPin = customerPin,
            ServiceOrderId = order.Id,
            EquipmentId = equipment.Id,
            Status = ConnectionStatus.Active,
            ActivatedDate = DateTime.Now,
            DiscountPercent = discountPercent
        };

        order.Status = OrderStatus.Connected;
        order.TechnicalNote = NexusBusinessRules.Truncate($"Connection activated & {requiredEquipmentQty}x hardware assigned ({equipment.EquipmentName}).", 300);

        _db.ConnectionAccounts.Add(newAccount);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Connection Activated • 16-Char Account ID: {accountCode} • Deducted {requiredEquipmentQty}x '{equipment.EquipmentName}' from stock (Bulk Discount: {discountPercent}%).";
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

                order.TechnicalNote = NexusBusinessRules.Truncate($"[PERMANENT DISCONNECTION] Connection terminated on {DateTime.Now:dd/MM/yyyy}. Security Deposit Refundable to customer: {NexusBusinessRules.FormatVnd(refundAmount)}.", 300);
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
    public async Task<IActionResult> TechCreateEquipment(string? equipmentName, string? category, int stockQuantity, decimal unitPrice, int vendorId)
    {
        if (string.IsNullOrWhiteSpace(equipmentName))
        {
            TempData["Error"] = "Please enter an equipment name.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        if (!await _db.Vendors.AnyAsync(v => v.Id == vendorId))
        {
            TempData["Error"] = "Selected hardware vendor not found.";
            return RedirectToAction(nameof(Index), new { tab = "technical" });
        }

        string cleanName = NexusBusinessRules.Truncate(equipmentName, 100);
        _db.Equipments.Add(new Equipment
        {
            EquipmentName = cleanName,
            Category = string.IsNullOrWhiteSpace(category) ? "Modem" : NexusBusinessRules.Truncate(category, 50),
            StockQuantity = Math.Max(0, stockQuantity),
            UnitPrice = Math.Max(1000m, unitPrice),
            VendorId = vendorId
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Technical Department added new equipment '{cleanName}' (Stock: {Math.Max(0, stockQuantity)}).";
        return RedirectToAction(nameof(Index), new { tab = "technical" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,Technical")]
    public async Task<IActionResult> TechUpdateEquipment(int equipmentId, string? equipmentName, string? category, decimal unitPrice, int stockQuantity)
    {
        var eq = await _db.Equipments.FindAsync(equipmentId);
        if (eq != null)
        {
            if (!string.IsNullOrWhiteSpace(equipmentName)) eq.EquipmentName = NexusBusinessRules.Truncate(equipmentName, 100);
            if (!string.IsNullOrWhiteSpace(category)) eq.Category = NexusBusinessRules.Truncate(category, 50);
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
        string? billingMonth,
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

        if (account.Status != ConnectionStatus.Active)
        {
            TempData["Error"] = $"Cannot generate bill for Account {account.AccountCode} because its status is {account.Status} (only Active connections can be billed).";
            return RedirectToAction(nameof(Index), new { tab = "accounts" });
        }

        string cleanMonth = string.IsNullOrWhiteSpace(billingMonth) ? DateTime.Now.ToString("MM/yyyy") : billingMonth.Trim();
        if (cleanMonth.Length > 30) cleanMonth = cleanMonth.Substring(0, 30);

        bool duplicateBillExists = await _db.Bills.AnyAsync(b =>
            b.ConnectionAccountId == connectionAccountId && b.BillingMonth == cleanMonth);
        if (duplicateBillExists)
        {
            TempData["Error"] = $"An invoice for Account {account.AccountCode} for billing month '{cleanMonth}' already exists.";
            return RedirectToAction(nameof(Index), new { tab = "accounts" });
        }

        string ymPrefix = $"NX-INV-{DateTime.Now:yyMM}-";
        var existingMonthBills = await _db.Bills
            .Where(b => b.BillNumber.StartsWith(ymPrefix))
            .Select(b => b.BillNumber)
            .ToListAsync();

        int maxBillSeq = existingMonthBills
            .Select(n => int.TryParse(n.Substring(ymPrefix.Length), out int seq) ? seq : 0)
            .DefaultIfEmpty(0)
            .Max();

        int nextBillSeq = maxBillSeq + 1;
        string billNumber = $"{ymPrefix}{nextBillSeq:D4}";
        while (await _db.Bills.AnyAsync(b => b.BillNumber == billNumber))
        {
            nextBillSeq++;
            billNumber = $"{ymPrefix}{nextBillSeq:D4}";
        }

        var bill = NexusBusinessRules.CalculateBill(
            account,
            cleanMonth,
            includeSecurityDeposit,
            Math.Max(0m, usageOrCallCharges),
            Math.Max(0m, equipmentReplacementCharge));
        bill.BillNumber = billNumber;

        _db.Bills.Add(bill);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Generated Invoice {bill.BillNumber} for Account {account.AccountCode} • Total Amount: {NexusBusinessRules.FormatVnd(bill.TotalAmount)}";
        return RedirectToAction(nameof(Index), new { tab = "accounts" });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Admin,RetailEmployee,Accounts")]
    public async Task<IActionResult> PayBill(int billId, string? paymentChannel, string returnTab = "accounts", decimal? paidAmount = null)
    {
        var bill = await _db.Bills
            .Include(b => b.ConnectionAccount)
            .FirstOrDefaultAsync(b => b.Id == billId);

        if (bill == null)
        {
            TempData["Error"] = "Invoice not found.";
            return RedirectToAction(nameof(Index), new { tab = returnTab });
        }

        if (bill.IsPaid)
        {
            TempData["Error"] = $"Invoice {bill.BillNumber} is already paid in full.";
            return RedirectToAction(nameof(Index), new { tab = returnTab });
        }

        if (paidAmount.HasValue && paidAmount.Value <= 0m)
        {
            TempData["Error"] = "Payment amount must be greater than 0 VNĐ.";
            return RedirectToAction(nameof(Index), new { tab = returnTab });
        }

        decimal remainingDue = bill.DueAmount;
        decimal amountToPay = paidAmount.HasValue
            ? Math.Min(remainingDue, paidAmount.Value)
            : remainingDue;

        bill.PaidAmount = Math.Min(bill.TotalAmount, bill.PaidAmount + amountToPay);
        bill.PaidDate = DateTime.Now;
        bill.PaymentChannel = string.IsNullOrWhiteSpace(paymentChannel) ? "NEXUS Retail Outlet" : NexusBusinessRules.Truncate(paymentChannel, 100);
        await _db.SaveChangesAsync();

        string statusSummary = bill.IsPaid
            ? "PAID IN FULL"
            : $"PARTIAL PAYMENT • Remaining Due: {NexusBusinessRules.FormatVnd(bill.DueAmount)}";

        TempData["Success"] = $"Recorded payment of {NexusBusinessRules.FormatVnd(amountToPay)} for Invoice {bill.BillNumber} via {bill.PaymentChannel} ({statusSummary}).";

        return RedirectToAction(nameof(Index), new { tab = returnTab });
    }
}
