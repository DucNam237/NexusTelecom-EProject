using Microsoft.EntityFrameworkCore;
using NexusFpt.Models;
using NexusFpt.Services;

namespace NexusFpt.Data;

public class NexusDbContext : DbContext
{
    public NexusDbContext(DbContextOptions<NexusDbContext> options) : base(options)
    {
    }

    public DbSet<RetailShop> RetailShops => Set<RetailShop>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<Equipment> Equipments => Set<Equipment>();
    public DbSet<ServicePlan> ServicePlans => Set<ServicePlan>();
    public DbSet<ServiceOrder> ServiceOrders => Set<ServiceOrder>();
    public DbSet<ConnectionAccount> ConnectionAccounts => Set<ConnectionAccount>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<CustomerFeedback> CustomerFeedbacks => Set<CustomerFeedback>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Employee>()
            .HasIndex(e => e.Username)
            .IsUnique();

        modelBuilder.Entity<Employee>()
            .HasIndex(e => e.EmployeeCode)
            .IsUnique();

        modelBuilder.Entity<Bill>()
            .HasIndex(b => b.BillNumber)
            .IsUnique();

        modelBuilder.Entity<ServiceOrder>()
            .HasIndex(o => o.OrderCode)
            .IsUnique();

        modelBuilder.Entity<ServiceOrder>()
            .HasOne(o => o.ServicePlan)
            .WithMany()
            .HasForeignKey(o => o.ServicePlanId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ServiceOrder>()
            .HasOne(o => o.RetailShop)
            .WithMany()
            .HasForeignKey(o => o.RetailShopId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ConnectionAccount>()
            .HasIndex(a => a.AccountCode)
            .IsUnique();

        modelBuilder.Entity<ConnectionAccount>()
            .HasOne(a => a.ServiceOrder)
            .WithOne(o => o.ConnectionAccount)
            .HasForeignKey<ConnectionAccount>(a => a.ServiceOrderId);
    }
}

public static class DbInitializer
{
    public static void Seed(NexusDbContext db)
    {
        db.Database.EnsureCreated();

        // Ensure SQL Server / SQLite schemas support PBKDF2 hashes, unique indexes (without duplicates), and CustomerUserId
        if (db.Database.IsSqlServer())
        {
            db.Database.ExecuteSqlRaw(@"
                IF EXISTS (
                    SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_NAME = 'Employees' AND COLUMN_NAME = 'Password' AND CHARACTER_MAXIMUM_LENGTH < 255
                )
                BEGIN
                    ALTER TABLE dbo.Employees ALTER COLUMN Password NVARCHAR(255) NOT NULL;
                END

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name IN ('IX_Employees_Username', 'UX_Employees_Username') AND object_id = OBJECT_ID('dbo.Employees'))
                   AND NOT EXISTS (SELECT 1 FROM dbo.Employees GROUP BY Username HAVING COUNT(*) > 1)
                    CREATE UNIQUE INDEX UX_Employees_Username ON dbo.Employees(Username);

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name IN ('IX_Employees_EmployeeCode', 'UX_Employees_EmployeeCode') AND object_id = OBJECT_ID('dbo.Employees'))
                   AND NOT EXISTS (SELECT 1 FROM dbo.Employees GROUP BY EmployeeCode HAVING COUNT(*) > 1)
                    CREATE UNIQUE INDEX UX_Employees_EmployeeCode ON dbo.Employees(EmployeeCode);

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name IN ('IX_Bills_BillNumber', 'UX_Bills_BillNumber') AND object_id = OBJECT_ID('dbo.Bills'))
                   AND NOT EXISTS (SELECT 1 FROM dbo.Bills GROUP BY BillNumber HAVING COUNT(*) > 1)
                    CREATE UNIQUE INDEX UX_Bills_BillNumber ON dbo.Bills(BillNumber);

                IF COL_LENGTH('dbo.ServiceOrders', 'CustomerUserId') IS NULL
                    ALTER TABLE dbo.ServiceOrders ADD CustomerUserId INT NULL;
            ");
        }
        else if (db.Database.IsSqlite())
        {
            var conn = db.Database.GetDbConnection();
            bool shouldClose = conn.State != System.Data.ConnectionState.Open;
            if (shouldClose) conn.Open();
            try
            {
                using var checkCmd = conn.CreateCommand();
                checkCmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ServiceOrders') WHERE name = 'CustomerUserId';";
                long colCount = Convert.ToInt64(checkCmd.ExecuteScalar() ?? 0L);
                if (colCount == 0L)
                {
                    using var alterCmd = conn.CreateCommand();
                    alterCmd.CommandText = "ALTER TABLE ServiceOrders ADD COLUMN CustomerUserId INTEGER NULL;";
                    alterCmd.ExecuteNonQuery();
                }
            }
            finally
            {
                if (shouldClose) conn.Close();
            }
        }

        // Migrate any legacy plaintext passwords to PBKDF2 hashes cleanly on startup
        if (db.Employees.Any())
        {
            bool hashedAny = false;
            foreach (var emp in db.Employees.ToList())
            {
                if (!PasswordSecurity.IsHashed(emp.Password))
                {
                    emp.Password = PasswordSecurity.HashPassword(emp.Password);
                    hashedAny = true;
                }
            }
            if (hashedAny)
            {
                db.SaveChanges();
            }
        }

        // Nếu CSDL đã tồn tại nhưng đang lưu mệnh giá nhỏ (< 10.000), tự động quy đổi sang VNĐ (nhân 1.000)
        if (db.ServicePlans.Any())
        {
            var oldPlans = db.ServicePlans.Where(p => p.BaseCharge < 10000m).ToList();
            if (oldPlans.Any())
            {
                foreach (var p in oldPlans)
                {
                    p.BaseCharge *= 1000m;
                    p.SecurityDeposit *= 1000m;
                    p.Validity = p.Validity switch
                    {
                        "1 Month" or "Monthly" => "1 Tháng",
                        "3 Months" or "Quarterly" => "3 Tháng (Quý)",
                        "6 Months" => "6 Tháng",
                        "1 Year" => "1 Năm",
                        _ => p.Validity
                    };
                }

                foreach (var eq in db.Equipments.Where(e => e.UnitPrice < 10000m))
                {
                    eq.UnitPrice *= 1000m;
                }

                foreach (var b in db.Bills.Where(x => x.TotalAmount < 100000m))
                {
                    b.PlanRentalAmount *= 1000m;
                    b.SecurityDepositAmount *= 1000m;
                    b.UsageOrCallCharges *= 1000m;
                    b.EquipmentReplacementCharge *= 1000m;
                    b.DiscountAmount *= 1000m;
                    b.ServiceTaxAmount = Math.Round(b.ServiceTaxAmount * 1000m, 0);
                    b.TotalAmount = Math.Round(b.TotalAmount * 1000m, 0);
                    b.PaidAmount = Math.Round(b.PaidAmount * 1000m, 0);
                }

                db.SaveChanges();
            }

            // One-time safe migration ONLY if legacy Vietnamese plan names remain (never resurrect intentionally deleted plans).
            var allDbPlans = db.ServicePlans.OrderBy(p => p.Id).ToList();
            bool hasLegacyVietnamesePlans = allDbPlans.Any(p =>
                p.PlanName.Contains("Cáp Quang") || p.PlanName.Contains("Internet Qua") ||
                p.PlanName.Contains("Internet Điện") || p.PlanName.Contains("Điện Thoại Bàn"));
            if (allDbPlans.Any() && hasLegacyVietnamesePlans)
            {
                foreach (var spec in GetOfficialSpecPlans())
                {
                    var existingByName = allDbPlans.FirstOrDefault(p => p.PlanName.Equals(spec.Name, StringComparison.OrdinalIgnoreCase));
                    if (existingByName != null)
                    {
                        continue;
                    }

                    if (hasLegacyVietnamesePlans)
                    {
                        var legacyMatch = allDbPlans.FirstOrDefault(p =>
                            p.ConnectionType == spec.Type &&
                            p.BaseCharge == spec.BaseCharge &&
                            (p.PlanName.Contains("Cáp Quang") || p.PlanName.Contains("Internet") || p.PlanName.Contains("Điện Thoại")));
                        if (legacyMatch != null)
                        {
                            legacyMatch.PlanName = spec.Name;
                            legacyMatch.SubCategory = spec.Sub;
                            legacyMatch.Validity = spec.Val;
                            legacyMatch.SecurityDeposit = spec.Deposit;
                            legacyMatch.CallChargeDetails = spec.Details;
                            continue;
                        }
                    }

                    // Add missing official plan only when count < 18 and no plan of same ConnectionType + Name exists
                    if (allDbPlans.Count < 18 && !allDbPlans.Any(p => p.ConnectionType == spec.Type && p.BaseCharge == spec.BaseCharge))
                    {
                        var newPlan = new ServicePlan
                        {
                            PlanName = spec.Name,
                            ConnectionType = spec.Type,
                            SubCategory = spec.Sub,
                            Validity = spec.Val,
                            BaseCharge = spec.BaseCharge,
                            SecurityDeposit = spec.Deposit,
                            CallChargeDetails = spec.Details,
                            IsActive = true
                        };
                        db.ServicePlans.Add(newPlan);
                        allDbPlans.Add(newPlan);
                    }
                }

                foreach (var eq in db.Equipments.ToList())
                {
                    if (eq.EquipmentName.Contains("Bộ Phát") || eq.EquipmentName.Contains("Wi-Fi Cáp Quang"))
                        eq.EquipmentName = "NEXUS Dual-Band Fiber Wi-Fi Gateway";
                    else if (eq.EquipmentName.Contains("Router Chuyên Dụng"))
                        eq.EquipmentName = "NEXUS Enterprise Core Gigabit Router";
                    else if (eq.EquipmentName.Contains("Bộ Modem Kết Nối"))
                        eq.EquipmentName = "NEXUS PSTN Dial-Up Modem";
                    else if (eq.EquipmentName.Contains("Máy Điện Thoại Bàn"))
                        eq.EquipmentName = "NEXUS Voice Fixed Telephone Handset";
                }

                db.SaveChanges();
            }

            // Đảm bảo có sẵn tài khoản mẫu Khách hàng (Customer) để kiểm thử đăng nhập & phân quyền
            if (!db.Employees.Any(e => e.Role == UserRole.Customer))
            {
                var defaultShopId = db.RetailShops.Select(s => (int?)s.Id).FirstOrDefault();
                db.Employees.Add(new Employee
                {
                    EmployeeCode = "KH-0001",
                    FullName = "Nguyễn Hoàng Nam (Khách Hàng)",
                    Username = "0909123456",
                    Password = PasswordSecurity.HashPassword("123"),
                    Role = UserRole.Customer,
                    Phone = "0909123456",
                    RetailShopId = defaultShopId
                });
                db.SaveChanges();
            }

            // Đảm bảo Điểm giao dịch (RetailShops) phủ sóng toàn quốc đủ 63 Tỉnh / Thành phố Việt Nam
            EnsureAllVietnamProvinceShops(db);
            return;
        }

        // 1. Điểm giao dịch NEXUS TELECOM
        var shops = new List<RetailShop>
        {
            new()
            {
                ShopName = "Điểm Giao Dịch Trung Tâm Sài Gòn",
                CityName = "TP. Hồ Chí Minh",
                CityCode = "028",
                Address = "33 Lê Duẩn, Quận 1, TP. Hồ Chí Minh",
                ContactPhone = "1800 9988 (Nhánh 028)"
            },
            new()
            {
                ShopName = "Điểm Giao Dịch Cầu Giấy — Hà Nội",
                CityName = "Hà Nội",
                CityCode = "024",
                Address = "29 Liễu Giai / Cầu Giấy, TP. Hà Nội",
                ContactPhone = "1800 9988 (Nhánh 024)"
            },
            new()
            {
                ShopName = "Điểm Giao Dịch Hải Châu — Miền Trung",
                CityName = "Đà Nẵng",
                CityCode = "023",
                Address = "74 Bạch Đằng, Quận Hải Châu, TP. Đà Nẵng",
                ContactPhone = "1800 9988 (Nhánh 023)"
            },
            new()
            {
                ShopName = "Điểm Giao Dịch Ninh Kiều — Đồng Bằng Sông Cửu Long",
                CityName = "Cần Thơ",
                CityCode = "029",
                Address = "209 Đường 30 Tháng 4, Quận Ninh Kiều, TP. Cần Thơ",
                ContactPhone = "1800 9988 (Nhánh 029)"
            }
        };
        db.RetailShops.AddRange(shops);
        db.SaveChanges();
        EnsureAllVietnamProvinceShops(db);

        // 2. Nhân sự 4 bộ phận + Khách hàng mẫu (băm mật khẩu PBKDF2)
        var employees = new List<Employee>
        {
            new()
            {
                EmployeeCode = "NX-ADM-001",
                FullName = "Hoàng Minh Quân",
                Username = "admin",
                Password = PasswordSecurity.HashPassword("123"),
                Role = UserRole.Admin,
                Phone = "0901888999",
                RetailShopId = shops[0].Id
            },
            new()
            {
                EmployeeCode = "NX-RET-002",
                FullName = "Đặng Ngọc Bảo Trâm",
                Username = "vpgd",
                Password = PasswordSecurity.HashPassword("123"),
                Role = UserRole.RetailEmployee,
                Phone = "0902666777",
                RetailShopId = shops[0].Id
            },
            new()
            {
                EmployeeCode = "NX-TEC-003",
                FullName = "Trần Quốc Khánh",
                Username = "kythuat",
                Password = PasswordSecurity.HashPassword("123"),
                Role = UserRole.Technical,
                Phone = "0903444555",
                RetailShopId = shops[0].Id
            },
            new()
            {
                EmployeeCode = "NX-ACC-004",
                FullName = "Vũ Phương Linh",
                Username = "ketoan",
                Password = PasswordSecurity.HashPassword("123"),
                Role = UserRole.Accounts,
                Phone = "0904222333",
                RetailShopId = shops[0].Id
            },
            new()
            {
                EmployeeCode = "KH-0001",
                FullName = "Nguyễn Hoàng Nam (Khách Hàng)",
                Username = "0909123456",
                Password = PasswordSecurity.HashPassword("123"),
                Role = UserRole.Customer,
                Phone = "0909123456",
                RetailShopId = shops[0].Id
            }
        };
        db.Employees.AddRange(employees);

        // 3. Nhà cung cấp & Thiết bị mạng (VNĐ)
        var vendors = new List<Vendor>
        {
            new()
            {
                VendorName = "Nokia & Alcatel-Lucent Việt Nam",
                ContactPerson = "Ông Hoàng Việt",
                Phone = "028-3822-9900",
                Address = "Khu Công Nghệ Cao TP. Thủ Đức, TP.HCM"
            },
            new()
            {
                VendorName = "Công Ty Thiết Bị Mạng Cisco & TP-Link",
                ContactPerson = "Bà Trần Thanh Lan",
                Phone = "024-3936-5500",
                Address = "Tòa nhà Keangnam, Phạm Hùng, Hà Nội"
            }
        };
        db.Vendors.AddRange(vendors);
        db.SaveChanges();

        var equipments = new List<Equipment>
        {
            new()
            {
                EquipmentName = "NEXUS Dual-Band Fiber Wi-Fi Gateway",
                Category = "Modem",
                StockQuantity = 48,
                UnitPrice = 450000m,
                VendorId = vendors[0].Id
            },
            new()
            {
                EquipmentName = "NEXUS Enterprise Core Gigabit Router",
                Category = "Router",
                StockQuantity = 32,
                UnitPrice = 850000m,
                VendorId = vendors[1].Id
            },
            new()
            {
                EquipmentName = "NEXUS PSTN Dial-Up Modem",
                Category = "Modem",
                StockQuantity = 25,
                UnitPrice = 250000m,
                VendorId = vendors[1].Id
            },
            new()
            {
                EquipmentName = "NEXUS Voice Fixed Telephone Handset",
                Category = "Handset",
                StockQuantity = 40,
                UnitPrice = 220000m,
                VendorId = vendors[0].Id
            }
        };
        db.Equipments.AddRange(equipments);

        // 4. Official 18 NEXUS ServicePlans seeded identically on first run
        var plans = GetOfficialSpecPlans().Select(spec => new ServicePlan
        {
            PlanName = spec.Name,
            ConnectionType = spec.Type,
            SubCategory = spec.Sub,
            Validity = spec.Val,
            BaseCharge = spec.BaseCharge,
            SecurityDeposit = spec.Deposit,
            CallChargeDetails = spec.Details,
            IsActive = true
        }).ToList();
        db.ServicePlans.AddRange(plans);
        db.SaveChanges();

        var broadbandSample = plans.First(p => p.ConnectionType == ConnectionType.Broadband && p.BaseCharge == 350000m);
        var dialUpSample = plans.First(p => p.ConnectionType == ConnectionType.DialUp && p.BaseCharge == 100000m);
        var landlineSample = plans.First(p => p.ConnectionType == ConnectionType.Landline && p.BaseCharge == 35000m);

        // 5. Dữ liệu Đơn hàng & Hợp đồng mẫu
        var order1 = new ServiceOrder
        {
            OrderCode = "B0000000001",
            CustomerName = "Hợp Tác Xã Nông Nghiệp & Dịch Vụ Hòa Tiến (14 Hộ)",
            Phone = "0909123456",
            Email = "htxhoatien@nexusmail.vn",
            InstallationAddress = "Cụm Dân Cư Thôn 3, Xã Hòa Tiến / Quận 1",
            AddressProofNumber = "GPKD-0316889900",
            NumberOfConnections = 14,
            HasExistingLandline = true,
            ServicePlanId = broadbandSample.Id,
            RetailShopId = shops[0].Id,
            Status = OrderStatus.Connected,
            TechnicalNote = "Khoảng cách cáp 95m tới hộp cáp trung tâm. Đã kéo dây và lắp Wi-Fi cho 14 hộ.",
            OrderDate = DateTime.Now.AddDays(-10)
        };

        var order2 = new ServiceOrder
        {
            OrderCode = "D0000000002",
            CustomerName = "Chú Lê Minh Khôi",
            Phone = "0918888999",
            Email = "khoi.le@nexusmail.vn",
            InstallationAddress = "Số 25 Đường Duy Tân, Quận Cầu Giấy, Hà Nội",
            AddressProofNumber = "CCCD-001095001234",
            NumberOfConnections = 1,
            HasExistingLandline = true,
            ServicePlanId = dialUpSample.Id,
            RetailShopId = shops[1].Id,
            Status = OrderStatus.Feasible,
            TechnicalNote = "Nhà chú Khôi đã có sẵn đường dây điện thoại bàn, tín hiệu tốt, sẵn sàng lắp Modem.",
            OrderDate = DateTime.Now.AddDays(-3)
        };

        var order3 = new ServiceOrder
        {
            OrderCode = "T0000000003",
            CustomerName = "Cô Phạm Thị Thu Thảo",
            Phone = "0987654321",
            Email = "thuthao.dn@nexusmail.vn",
            InstallationAddress = "102 Nguyễn Văn Linh, Quận Hải Châu, Đà Nẵng",
            AddressProofNumber = "CCCD-048198005678",
            NumberOfConnections = 1,
            HasExistingLandline = false,
            ServicePlanId = landlineSample.Id,
            RetailShopId = shops[2].Id,
            Status = OrderStatus.PendingFeasibility,
            TechnicalNote = "Đang chờ kỹ thuật viên địa phương tới nhà kiểm tra khoảng cách kéo dây.",
            OrderDate = DateTime.Now.AddDays(-1)
        };

        db.ServiceOrders.AddRange(order1, order2, order3);
        db.SaveChanges();

        var account1 = new ConnectionAccount
        {
            AccountCode = NexusBusinessRules.GenerateAccountCode(ConnectionType.Broadband, "028", 1),
            CustomerPin = NexusBusinessRules.GenerateCustomerPin(1),
            ServiceOrderId = order1.Id,
            EquipmentId = equipments[0].Id,
            Status = ConnectionStatus.Active,
            ActivatedDate = DateTime.Now.AddDays(-8),
            DiscountPercent = NexusBusinessRules.CalculateBulkDiscountPercent(order1.NumberOfConnections)
        };
        db.ConnectionAccounts.Add(account1);
        db.SaveChanges();

        account1.ServiceOrder = order1;
        order1.ServicePlan = broadbandSample;

        var sampleBill = NexusBusinessRules.CalculateBill(
            account1,
            billingMonth: DateTime.Now.ToString("MM/yyyy"),
            includeSecurityDeposit: true,
            usageOrCallCharges: 0m,
            equipmentReplacementCharge: 0m);
        sampleBill.BillNumber = "NX-INV-2611-001";
        db.Bills.Add(sampleBill);

        db.CustomerFeedbacks.AddRange(
            new CustomerFeedback
            {
                CustomerName = "Bác Nguyễn Văn Hòa (Hợp Tác Xã Hòa Tiến)",
                PhoneOrAccountCode = "B028000000000001",
                Subject = "Bà con trong thôn rủ nhau lắp chung 14 hộ được giảm hẳn 25%",
                Content = "Chú kỹ thuật viên nhiệt tình, kéo dây gọn gàng. Cả xóm gom lại đăng ký 14 đường truyền nên được giảm 25% cả tiền cước lẫn tiền đặt cọc.",
                Rating = 5,
                CreatedAt = DateTime.Now.AddDays(-2)
            },
            new CustomerFeedback
            {
                CustomerName = "Anh Nguyễn Hải Đăng (Cửa hàng tạp hóa Quận 1)",
                PhoneOrAccountCode = "0909888777",
                Subject = "Giao diện chữ to rõ ràng, tính tiền VNĐ rất dễ nhìn",
                Content = "Bố mẹ mình ở quê vào xem bảng giá bằng tiền Việt và bấm nút tính thử tiền rất dễ hiểu, không cần nhờ con cái giải thích.",
                Rating = 5,
                CreatedAt = DateTime.Now.AddDays(-1)
            }
        );

        db.SaveChanges();
    }

    private static (ConnectionType Type, decimal BaseCharge, decimal Deposit, string Name, string Sub, string Val, string Details)[] GetOfficialSpecPlans() => new[]
    {
        // --- DIAL-UP CONNECTION (7 plans • Security Deposit: 325,000 ₫) ---
        (ConnectionType.DialUp, 50000m, 325000m, "NEXUS Dial-Up Pulse 10H", "Hourly Basis", "1 Month", "10 Hours Dial-Up Internet access — 1 Month validity (Requires active NEXUS Landline)."),
        (ConnectionType.DialUp, 130000m, 325000m, "NEXUS Dial-Up Pulse 30H", "Hourly Basis", "3 Months", "30 Hours Dial-Up Internet access — 3 Months validity."),
        (ConnectionType.DialUp, 260000m, 325000m, "NEXUS Dial-Up Pulse 60H", "Hourly Basis", "6 Months", "60 Hours Dial-Up Internet access — 6 Months validity."),
        (ConnectionType.DialUp, 75000m, 325000m, "NEXUS Dial-Up 28K Unlimited — Monthly", "Unlimited 28Kbps", "1 Month", "Unlimited 28Kbps Dial-Up Internet connection — Monthly tariff."),
        (ConnectionType.DialUp, 150000m, 325000m, "NEXUS Dial-Up 28K Unlimited — Quarterly", "Unlimited 28Kbps", "3 Months (Quarterly)", "Unlimited 28Kbps Dial-Up Internet connection — Quarterly tariff."),
        (ConnectionType.DialUp, 100000m, 325000m, "NEXUS Dial-Up 56K Unlimited — Monthly", "Unlimited 56Kbps", "1 Month", "Unlimited 56Kbps high-speed Dial-Up connection — Monthly tariff."),
        (ConnectionType.DialUp, 180000m, 325000m, "NEXUS Dial-Up 56K Unlimited — Quarterly", "Unlimited 56Kbps", "3 Months (Quarterly)", "Unlimited 56Kbps high-speed Dial-Up connection — Quarterly tariff."),

        // --- BROADBAND CONNECTION (6 plans • Security Deposit: 500,000 ₫) ---
        (ConnectionType.Broadband, 175000m, 500000m, "NEXUS Fiber Flex 30H", "Hourly Basis", "1 Month", "30 Hours Broadband Fiber high-speed access — 1 Month validity."),
        (ConnectionType.Broadband, 315000m, 500000m, "NEXUS Fiber Flex 60H", "Hourly Basis", "6 Months", "60 Hours Broadband Fiber high-speed access — 6 Months validity."),
        (ConnectionType.Broadband, 225000m, 500000m, "NEXUS Core 64 Unlimited — Monthly", "Unlimited 64Kbps", "1 Month", "Unlimited 64Kbps Broadband Fiber connection 24/7 — Monthly tariff."),
        (ConnectionType.Broadband, 400000m, 500000m, "NEXUS Core 64 Unlimited — Quarterly", "Unlimited 64Kbps", "3 Months (Quarterly)", "Unlimited 64Kbps Broadband Fiber connection 24/7 — Quarterly tariff."),
        (ConnectionType.Broadband, 350000m, 500000m, "NEXUS Hyper 128 Pro — Monthly", "Unlimited 128Kbps", "1 Month", "Unlimited 128Kbps Enterprise & Home Broadband Fiber — Monthly tariff."),
        (ConnectionType.Broadband, 445000m, 500000m, "NEXUS Hyper 128 Pro — Quarterly", "Unlimited 128Kbps", "3 Months (Quarterly)", "Unlimited 128Kbps Enterprise & Home Broadband Fiber — Quarterly tariff."),

        // --- LANDLINE CONNECTION (5 plans • Security Deposit: 250,000 ₫) ---
        (ConnectionType.Landline, 75000m, 250000m, "NEXUS Voice Local — Annual", "Local Plan", "1 Year", "Annual Landline subscription (Unlimited Rental) + Local call rate: 550 ₫/min."),
        (ConnectionType.Landline, 35000m, 250000m, "NEXUS Voice Local — Monthly", "Local Plan", "1 Month", "Monthly Landline subscription + Local call rate: 750 ₫/min."),
        (ConnectionType.Landline, 125000m, 250000m, "NEXUS Voice STD National — Monthly", "STD Plan", "1 Month", "Local: 700 ₫/min • Long-distance (STD): 2.250 ₫/min • Mobile Messaging: 1.000 ₫/min."),
        (ConnectionType.Landline, 420000m, 250000m, "NEXUS Voice STD National — Half-Yearly", "STD Plan", "6 Months", "Local: 600 ₫/min • Long-distance (STD): 2.000 ₫/min • Mobile Messaging: 1.150 ₫/min."),
        (ConnectionType.Landline, 750000m, 250000m, "NEXUS Voice STD National — Annual", "STD Plan", "1 Year", "Local: 600 ₫/min • Long-distance (STD): 1.750 ₫/min • Mobile Messaging: 1.250 ₫/min.")
    };

    /// <summary>
    /// Ensures all 34 merged Vietnamese provinces exist with UNIQUE 3-digit CityCodes, without deleting or overwriting Admin-managed shops.
    /// </summary>
    private static void EnsureAllVietnamProvinceShops(NexusDbContext db)
    {
        var merged34Provinces = new (string CityName, string CityCode, string Address)[]
        {
            ("TP. Hà Nội", "024", "29 Liễu Giai, Phường Ba Đình, TP. Hà Nội"),
            ("TP. Hồ Chí Minh", "028", "33 Lê Duẩn, Phường Sài Gòn, TP. Hồ Chí Minh (TP.HCM - Bình Dương - Vũng Tàu)"),
            ("TP. Hải Phòng", "022", "18 Lạch Tray, Phường Ngô Quyền, TP. Hải Phòng (Hải Phòng - Hải Dương)"),
            ("TP. Đà Nẵng", "023", "74 Bạch Đằng, Phường Hải Châu, TP. Đà Nẵng (Đà Nẵng - Quảng Nam)"),
            ("TP. Huế", "054", "Trung tâm Phường Thuận Hóa, TP. Huế"),
            ("TP. Cần Thơ", "029", "209 Đường 30/4, Phường Ninh Kiều, TP. Cần Thơ (Cần Thơ - Sóc Trăng - Hậu Giang)"),
            ("Tỉnh Tuyên Quang", "027", "Phường Minh Xuân, Tỉnh Tuyên Quang (Tuyên Quang - Hà Giang)"),
            ("Tỉnh Lào Cai", "020", "Phường Yên Bái / Lào Cai, Tỉnh Lào Cai (Lào Cai - Yên Bái)"),
            ("Tỉnh Thái Nguyên", "208", "Phường Trưng Vương, Tỉnh Thái Nguyên (Thái Nguyên - Bắc Kạn)"),
            ("Tỉnh Phú Thọ", "021", "Phường Gia Cẩm, Tỉnh Phú Thọ (Phú Thọ - Vĩnh Phúc - Hòa Bình)"),
            ("Tỉnh Bắc Ninh", "222", "Phường Bắc Giang / Suối Hoa, Tỉnh Bắc Ninh (Bắc Ninh - Bắc Giang)"),
            ("Tỉnh Hưng Yên", "032", "Phường Hiến Nam, Tỉnh Hưng Yên (Hưng Yên - Thái Bình)"),
            ("Tỉnh Ninh Bình", "030", "Phường Hoa Lư, Tỉnh Ninh Bình (Ninh Bình - Hà Nam - Nam Định)"),
            ("Tỉnh Quảng Ninh", "033", "Phường Hạ Long, Tỉnh Quảng Ninh"),
            ("Tỉnh Lạng Sơn", "025", "Phường Đông Kinh, Tỉnh Lạng Sơn"),
            ("Tỉnh Cao Bằng", "026", "Phường Hợp Giang, Tỉnh Cao Bằng"),
            ("Tỉnh Điện Biên", "215", "Phường Điện Biên Phủ, Tỉnh Điện Biên"),
            ("Tỉnh Lai Châu", "213", "Phường Tân Phong, Tỉnh Lai Châu"),
            ("Tỉnh Sơn La", "212", "Phường Tô Hiệu, Tỉnh Sơn La"),
            ("Tỉnh Thanh Hóa", "037", "Phường Hạc Thành, Tỉnh Thanh Hóa"),
            ("Tỉnh Nghệ An", "038", "Phường Trường Thi, Tỉnh Nghệ An"),
            ("Tỉnh Hà Tĩnh", "039", "Phường Thành Sen, Tỉnh Hà Tĩnh"),
            ("Tỉnh Quảng Trị", "052", "Phường Đồng Hới, Tỉnh Quảng Trị (Quảng Bình - Quảng Trị)"),
            ("Tỉnh Quảng Ngãi", "055", "Phường Cẩm Thành, Tỉnh Quảng Ngãi (Quảng Ngãi - Kon Tum)"),
            ("Tỉnh Gia Lai", "056", "Phường Quy Nhơn / Pleiku, Tỉnh Gia Lai (Gia Lai - Bình Định)"),
            ("Tỉnh Khánh Hòa", "058", "Phường Nha Trang, Tỉnh Khánh Hòa (Khánh Hòa - Ninh Thuận)"),
            ("Tỉnh Lâm Đồng", "063", "Phường Xuân Hương - Đà Lạt, Tỉnh Lâm Đồng (Lâm Đồng - Đắk Nông - Bình Thuận)"),
            ("Tỉnh Đắk Lắk", "050", "Phường Buôn Ma Thuột, Tỉnh Đắk Lắk (Đắk Lắk - Phú Yên)"),
            ("Tỉnh Đồng Nai", "061", "Phường Biên Hòa, Tỉnh Đồng Nai (Đồng Nai - Bình Phước)"),
            ("Tỉnh Tây Ninh", "072", "Phường Long An / Tây Ninh, Tỉnh Tây Ninh (Tây Ninh - Long An)"),
            ("Tỉnh Vĩnh Long", "070", "Phường Long Châu, Tỉnh Vĩnh Long (Vĩnh Long - Bến Tre - Trà Vinh)"),
            ("Tỉnh Đồng Tháp", "067", "Phường Mỹ Tho / Cao Lãnh, Tỉnh Đồng Tháp (Đồng Tháp - Tiền Giang)"),
            ("Tỉnh Cà Mau", "078", "Phường Tân Thành, Tỉnh Cà Mau (Cà Mau - Bạc Liêu)"),
            ("Tỉnh An Giang", "077", "Phường Rạch Giá / Long Xuyên, Tỉnh An Giang (An Giang - Kiên Giang)")
        };

        var allExisting = db.RetailShops.ToList();
        bool changed = false;

        // Normalize legacy unprefixed main city names once
        foreach (var s in allExisting)
        {
            if (s.CityName == "Hà Nội") { s.CityName = "TP. Hà Nội"; changed = true; }
            else if (s.CityName == "Đà Nẵng") { s.CityName = "TP. Đà Nẵng"; changed = true; }
            else if (s.CityName == "Cần Thơ") { s.CityName = "TP. Cần Thơ"; changed = true; }
        }

        // Only insert missing official 34 provinces or fix previously colliding CityCodes without overwriting Admin shop edits
        foreach (var p in merged34Provinces)
        {
            var found = allExisting.FirstOrDefault(s => s.CityName.Equals(p.CityName, StringComparison.OrdinalIgnoreCase));
            if (found != null)
            {
                if ((p.CityName == "Tỉnh Thái Nguyên" && found.CityCode == "028") ||
                    (p.CityName == "Tỉnh Bắc Ninh" && found.CityCode == "022") ||
                    (p.CityName == "Tỉnh Sơn La" && found.CityCode == "022") ||
                    (p.CityName == "Tỉnh Điện Biên" && found.CityCode == "023") ||
                    (p.CityName == "Tỉnh Lai Châu" && found.CityCode == "023"))
                {
                    found.CityCode = p.CityCode;
                    found.ContactPhone = $"1800 9988 ({p.CityCode})";
                    changed = true;
                }
            }
            else
            {
                db.RetailShops.Add(new RetailShop
                {
                    CityName = p.CityName,
                    CityCode = p.CityCode,
                    ShopName = $"NEXUS Retail Outlet — {p.CityName}",
                    Address = p.Address,
                    ContactPhone = $"1800 9988 ({p.CityCode})"
                });
                changed = true;
            }
        }

        if (changed)
        {
            db.SaveChanges();
        }
    }
}
