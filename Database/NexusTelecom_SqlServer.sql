-- =============================================================================
-- KỊCH BẢN TẠO & XEM DỮ LIỆU CSDL SQL SERVER: NEXUS TELECOM (NexusTelecomDB)
-- Hướng dẫn:
--   1. Copy toàn bộ file này dán vào cửa sổ "New Query" trong SQL Server (SSMS)
--   2. Nhấn phím F5 (hoặc bấm nút ▷ Execute trên thanh công cụ)
--   3. Toàn bộ bảng dữ liệu sẽ được tạo và HIỂN THỊ NGAY BÊN DƯỚI màn hình!
-- =============================================================================

USE master;
GO

IF NOT EXISTS (SELECT name FROM sys.databases WHERE name = N'NexusTelecomDB')
BEGIN
    CREATE DATABASE NexusTelecomDB;
END
GO

USE NexusTelecomDB;
GO

-- 1. Bảng Điểm giao dịch (RetailShops)
IF OBJECT_ID('dbo.RetailShops', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.RetailShops (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ShopName NVARCHAR(100) NOT NULL,
        CityName NVARCHAR(50) NOT NULL,
        CityCode NVARCHAR(3) NOT NULL,
        Address NVARCHAR(200) NOT NULL,
        ContactPhone NVARCHAR(20) NOT NULL
    );
END
GO

-- 2. Bảng Nhân sự 4 khối vận hành & Khách hàng (Employees)
IF OBJECT_ID('dbo.Employees', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Employees (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        EmployeeCode NVARCHAR(50) NOT NULL UNIQUE,
        FullName NVARCHAR(100) NOT NULL,
        Username NVARCHAR(50) NOT NULL UNIQUE,
        Password NVARCHAR(255) NOT NULL,
        Role INT NOT NULL, -- 0: Admin, 1: RetailEmployee, 2: Technical, 3: Accounts, 4: Customer
        Phone NVARCHAR(20) NOT NULL,
        RetailShopId INT NULL,
        CONSTRAINT FK_Employees_RetailShops_RetailShopId
            FOREIGN KEY (RetailShopId) REFERENCES dbo.RetailShops(Id)
    );
END
GO

-- 3. Bảng Đối tác cung ứng phần cứng (Vendors)
IF OBJECT_ID('dbo.Vendors', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Vendors (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        VendorName NVARCHAR(100) NOT NULL,
        ContactPerson NVARCHAR(100) NOT NULL,
        Phone NVARCHAR(20) NOT NULL,
        Address NVARCHAR(200) NOT NULL
    );
END
GO

-- 4. Bảng Kho Thiết bị mạng Modem / Router (Equipments)
IF OBJECT_ID('dbo.Equipments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Equipments (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        EquipmentName NVARCHAR(100) NOT NULL,
        Category NVARCHAR(50) NOT NULL,
        StockQuantity INT NOT NULL,
        UnitPrice DECIMAL(18,2) NOT NULL,
        VendorId INT NOT NULL,
        CONSTRAINT FK_Equipments_Vendors_VendorId
            FOREIGN KEY (VendorId) REFERENCES dbo.Vendors(Id) ON DELETE CASCADE
    );
END
GO

-- 5. Bảng Danh mục Gói cước (ServicePlans)
IF OBJECT_ID('dbo.ServicePlans', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServicePlans (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        PlanName NVARCHAR(120) NOT NULL,
        ConnectionType INT NOT NULL, -- 0: DialUp, 1: Broadband, 2: Landline
        SubCategory NVARCHAR(80) NOT NULL,
        Validity NVARCHAR(50) NOT NULL,
        BaseCharge DECIMAL(18,2) NOT NULL,
        SecurityDeposit DECIMAL(18,2) NOT NULL,
        CallChargeDetails NVARCHAR(300) NOT NULL,
        IsActive BIT NOT NULL DEFAULT 1
    );
END
GO

-- 6. Bảng Đơn đăng ký dịch vụ (ServiceOrders - OrderCode 11 ký tự)
IF OBJECT_ID('dbo.ServiceOrders', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceOrders (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        OrderCode NVARCHAR(11) NOT NULL UNIQUE,
        CustomerName NVARCHAR(100) NOT NULL,
        Phone NVARCHAR(20) NOT NULL,
        Email NVARCHAR(100) NOT NULL,
        InstallationAddress NVARCHAR(250) NOT NULL,
        AddressProofNumber NVARCHAR(100) NOT NULL,
        NumberOfConnections INT NOT NULL DEFAULT 1,
        HasExistingLandline BIT NOT NULL DEFAULT 0,
        ServicePlanId INT NOT NULL,
        RetailShopId INT NOT NULL,
        CustomerUserId INT NULL,
        Status INT NOT NULL DEFAULT 0, -- 0: PendingFeasibility, 1: Feasible, 2: NotFeasible, 3: Connected, 4: AwaitingStaffConfirmation
        TechnicalNote NVARCHAR(300) NOT NULL,
        OrderDate DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        CONSTRAINT FK_ServiceOrders_ServicePlans_ServicePlanId
            FOREIGN KEY (ServicePlanId) REFERENCES dbo.ServicePlans(Id) ON DELETE NO ACTION,
        CONSTRAINT FK_ServiceOrders_RetailShops_RetailShopId
            FOREIGN KEY (RetailShopId) REFERENCES dbo.RetailShops(Id) ON DELETE NO ACTION
    );
END
GO

-- 7. Bảng Hợp đồng Thuê bao (ConnectionAccounts - AccountCode 16 ký tự)
IF OBJECT_ID('dbo.ConnectionAccounts', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ConnectionAccounts (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        AccountCode NVARCHAR(16) NOT NULL UNIQUE,
        CustomerPin NVARCHAR(10) NOT NULL,
        ServiceOrderId INT NOT NULL UNIQUE,
        EquipmentId INT NULL,
        Status INT NOT NULL DEFAULT 0, -- 0: Active, 1: TemporarilyInactive, 2: PermanentlyInactive
        ActivatedDate DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        DiscountPercent DECIMAL(5,2) NOT NULL DEFAULT 0,
        CONSTRAINT FK_ConnectionAccounts_ServiceOrders_ServiceOrderId
            FOREIGN KEY (ServiceOrderId) REFERENCES dbo.ServiceOrders(Id) ON DELETE CASCADE,
        CONSTRAINT FK_ConnectionAccounts_Equipments_EquipmentId
            FOREIGN KEY (EquipmentId) REFERENCES dbo.Equipments(Id)
    );
END
GO

-- 8. Bảng Hóa đơn trả sau (Bills - Thuế dịch vụ 12.24%)
IF OBJECT_ID('dbo.Bills', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Bills (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        BillNumber NVARCHAR(30) NOT NULL UNIQUE,
        ConnectionAccountId INT NOT NULL,
        BillingMonth NVARCHAR(30) NOT NULL,
        PlanRentalAmount DECIMAL(18,2) NOT NULL,
        SecurityDepositAmount DECIMAL(18,2) NOT NULL,
        UsageOrCallCharges DECIMAL(18,2) NOT NULL,
        EquipmentReplacementCharge DECIMAL(18,2) NOT NULL,
        DiscountAmount DECIMAL(18,2) NOT NULL,
        ServiceTaxAmount DECIMAL(18,2) NOT NULL,
        TotalAmount DECIMAL(18,2) NOT NULL,
        PaidAmount DECIMAL(18,2) NOT NULL DEFAULT 0,
        PaymentChannel NVARCHAR(100) NOT NULL,
        GeneratedDate DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
        DueDate DATETIME2 NOT NULL,
        PaidDate DATETIME2 NULL,
        CONSTRAINT FK_Bills_ConnectionAccounts_ConnectionAccountId
            FOREIGN KEY (ConnectionAccountId) REFERENCES dbo.ConnectionAccounts(Id) ON DELETE CASCADE
    );
END
GO

-- 9. Bảng Đánh giá khách hàng (CustomerFeedbacks)
IF OBJECT_ID('dbo.CustomerFeedbacks', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.CustomerFeedbacks (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        CustomerName NVARCHAR(100) NOT NULL,
        PhoneOrAccountCode NVARCHAR(30) NOT NULL,
        Subject NVARCHAR(150) NOT NULL,
        Content NVARCHAR(1000) NOT NULL,
        Rating INT NOT NULL DEFAULT 5,
        CreatedAt DATETIME2 NOT NULL DEFAULT SYSDATETIME()
    );
END
GO

-- =============================================================================
-- NẠP DỮ LIỆU MẪU (NẾU BẢNG ĐANG TRỐNG)
-- =============================================================================
IF NOT EXISTS (SELECT 1 FROM dbo.RetailShops)
BEGIN
    INSERT INTO dbo.RetailShops (ShopName, CityName, CityCode, Address, ContactPhone) VALUES
    (N'NEXUS Retail Outlet — TP. Hồ Chí Minh', N'TP. Hồ Chí Minh', N'028', N'33 Lê Duẩn, Phường Sài Gòn, TP. Hồ Chí Minh', N'1800 9988 (028)'),
    (N'NEXUS Retail Outlet — TP. Hà Nội', N'TP. Hà Nội', N'024', N'29 Liễu Giai, Phường Ba Đình, TP. Hà Nội', N'1800 9988 (024)'),
    (N'NEXUS Retail Outlet — TP. Đà Nẵng', N'TP. Đà Nẵng', N'023', N'74 Bạch Đằng, Phường Hải Châu, TP. Đà Nẵng', N'1800 9988 (023)'),
    (N'NEXUS Retail Outlet — TP. Cần Thơ', N'TP. Cần Thơ', N'029', N'209 Đường 30 Tháng 4, Phường Ninh Kiều, TP. Cần Thơ', N'1800 9988 (029)');

    INSERT INTO dbo.Employees (EmployeeCode, FullName, Username, Password, Role, Phone, RetailShopId) VALUES
    (N'NX-ADM-001', N'Hoàng Minh Quân', N'admin', N'123', 0, N'0901888999', 1),
    (N'NX-RET-002', N'Đặng Ngọc Bảo Trâm', N'vpgd', N'123', 1, N'0902666777', 1),
    (N'NX-TEC-003', N'Trần Quốc Khánh', N'kythuat', N'123', 2, N'0903444555', 1),
    (N'NX-ACC-004', N'Vũ Phương Linh', N'ketoan', N'123', 3, N'0904222333', 1),
    (N'KH-0001', N'Nguyễn Hoàng Nam (Khách Hàng)', N'khachhang1', N'123', 4, N'0909123456', 1);

    INSERT INTO dbo.Vendors (VendorName, ContactPerson, Phone, Address) VALUES
    (N'Nokia & Alcatel-Lucent Optical Systems', N'Mr. Victor Hoang', N'028-3822-9900', N'Khu Công Nghệ Cao TP. Thủ Đức, TP.HCM'),
    (N'Cisco & Ubiquiti Enterprise Lab', N'Ms. Elena Tran', N'024-3936-5500', N'Keangnam Landmark 72, Phạm Hùng, Hà Nội');

    INSERT INTO dbo.Equipments (EquipmentName, Category, StockQuantity, UnitPrice, VendorId) VALUES
    (N'Bộ Phát Wi-Fi Cáp Quang NEXUS 2 Băng Tần', N'Modem', 48, 450000.00, 1),
    (N'Router Chuyên Dụng Cửa Hàng & Doanh Nghiệp', N'Router', 32, 850000.00, 2),
    (N'Bộ Modem Kết Nối Qua Đường Dây Điện Thoại (Dial-Up)', N'Modem', 25, 250000.00, 2),
    (N'Máy Điện Thoại Bàn Cố Định NEXUS Voice', N'Modem', 40, 220000.00, 1);

    INSERT INTO dbo.ServicePlans (PlanName, ConnectionType, SubCategory, Validity, BaseCharge, SecurityDeposit, CallChargeDetails, IsActive) VALUES
    (N'Cáp Quang Theo Giờ 30H (Cơ Bản)', 1, N'Tính Theo Giờ', N'1 Tháng', 175000.00, 500000.00, N'30 giờ sử dụng Internet cáp quang tốc độ cao — Hạn dùng 1 tháng.', 1),
    (N'Cáp Quang Theo Giờ 60H (Tiết Kiệm)', 1, N'Tính Theo Giờ', N'6 Tháng', 315000.00, 500000.00, N'60 giờ sử dụng Internet cáp quang tốc độ cao — Hạn dùng 6 tháng.', 1),
    (N'Cáp Quang Gia Đình 64Kbps — Gói Tháng', 1, N'Trọn Gói Không Giới Hạn', N'1 Tháng', 225000.00, 500000.00, N'Dùng thoải mái cả tháng không giới hạn dung lượng.', 1),
    (N'Cáp Quang Tốc Độ Cao 128Kbps — Gói Tháng', 1, N'Tốc Độ Cao 128Kbps', N'1 Tháng', 350000.00, 500000.00, N'Đường truyền mạnh mẽ cho gia đình nhiều thiết bị & cửa hàng.', 1),
    (N'Internet Qua Đường Điện Thoại 10 Giờ', 0, N'Tính Theo Giờ', N'1 Tháng', 50000.00, 325000.00, N'10 giờ lên mạng trong 1 tháng.', 1),
    (N'Internet Điện Thoại Trọn Gói 56Kbps — Tháng', 0, N'Trọn Gói 56Kbps', N'1 Tháng', 100000.00, 325000.00, N'Tốc độ 56Kbps không giới hạn thời gian cả tháng.', 1),
    (N'Điện Thoại Bàn Nội Hạt — Gói Tháng', 2, N'Gọi Nội Hạt (Local)', N'1 Tháng', 35000.00, 250000.00, N'Thuê bao hàng tháng 35.000 ₫ + Cước gọi nội hạt: 750 ₫/phút.', 1),
    (N'Điện Thoại Bàn Liên Tỉnh (STD) — Gói Tháng', 2, N'Gọi Liên Tỉnh (STD)', N'1 Tháng', 125000.00, 250000.00, N'Nội hạt: 700 ₫/phút • Liên tỉnh: 2.250 ₫/phút.', 1);

    INSERT INTO dbo.ServiceOrders (OrderCode, CustomerName, Phone, Email, InstallationAddress, AddressProofNumber, NumberOfConnections, HasExistingLandline, ServicePlanId, RetailShopId, Status, TechnicalNote, OrderDate) VALUES
    (N'B0000000001', N'Hợp Tác Xã Nông Nghiệp & Dịch Vụ Hòa Tiến (14 Hộ)', N'0909123456', N'htxhoatien@nexusmail.vn', N'Cụm Dân Cư Thôn 3, Xã Hòa Tiến / Quận 1', N'GPKD-0316889900', 14, 1, 4, 1, 3, N'Khoảng cách cáp 95m tới hộp cáp. Đã kéo dây và lắp Wi-Fi cho 14 hộ.', DATEADD(DAY, -10, SYSDATETIME())),
    (N'D0000000002', N'Chú Lê Minh Khôi', N'0918888999', N'khoi.le@nexusmail.vn', N'Số 25 Đường Duy Tân, Quận Cầu Giấy, Hà Nội', N'CCCD-001095001234', 1, 1, 6, 2, 1, N'Nhà chú Khôi đã có sẵn đường dây điện thoại bàn, sẵn sàng lắp Modem.', DATEADD(DAY, -3, SYSDATETIME())),
    (N'T0000000003', N'Cô Phạm Thị Thu Thảo', N'0987654321', N'thuthao.dn@nexusmail.vn', N'102 Nguyễn Văn Linh, Quận Hải Châu, Đà Nẵng', N'CCCD-048198005678', 1, 0, 8, 3, 0, N'Đang chờ kỹ thuật viên địa phương tới nhà kiểm tra khoảng cách kéo dây.', DATEADD(DAY, -1, SYSDATETIME()));

    INSERT INTO dbo.ConnectionAccounts (AccountCode, CustomerPin, ServiceOrderId, EquipmentId, Status, ActivatedDate, DiscountPercent) VALUES
    (N'B028000000000001', N'8400000001', 1, 1, 0, DATEADD(DAY, -8, SYSDATETIME()), 25.00);

    INSERT INTO dbo.Bills (BillNumber, ConnectionAccountId, BillingMonth, PlanRentalAmount, SecurityDepositAmount, UsageOrCallCharges, EquipmentReplacementCharge, DiscountAmount, ServiceTaxAmount, TotalAmount, PaidAmount, PaymentChannel, GeneratedDate, DueDate) VALUES
    (N'NX-INV-2611-001', 1, N'11/2026', 4900000.00, 7000000.00, 0.00, 0.00, 2975000.00, 1092420.00, 10017420.00, 0.00, N'', SYSDATETIME(), DATEADD(DAY, 15, SYSDATETIME()));
END
GO

-- =============================================================================
-- HIỂN THỊ DỮ LIỆU CÁC BẢNG NGAY TRÊN MÀN HÌNH SSMS
-- =============================================================================
SELECT * FROM dbo.RetailShops;
SELECT * FROM dbo.Employees;
SELECT * FROM dbo.ServicePlans;
SELECT * FROM dbo.ServiceOrders;
SELECT * FROM dbo.ConnectionAccounts;
SELECT * FROM dbo.Bills;
GO
