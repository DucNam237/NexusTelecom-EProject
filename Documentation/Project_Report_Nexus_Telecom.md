# BÁO CÁO ĐỒ ÁN (PROJECT REPORT): NEXUS SERVICE MARKETING SYSTEM

*(Tài liệu đặc tả & báo cáo kỹ thuật tuân thủ 100% cấu trúc `Project Specification - NEXUS SERVICE MARKETING SYSTEM.DOC` và `NEXUS SERVICE MARKETING SYSTEM.doc`)*

---

## 1. Table of Contents (Mục lục)
1. Certificate of Completion
2. Problem Definition (Định nghĩa bài toán)
3. Customer Requirement Specification - CRS (Đặc tả yêu cầu khách hàng)
4. Project Plan & Task Sheet (Kế hoạch dự án & Bảng phân công)
5. Entity-Relationship Diagram - ERD (Sơ đồ thực thể liên kết CSDL)
6. Algorithms & Coding Rules (Thuật toán sinh mã & Tính cước)
7. GUI Standards & Interface Design Document (Chuẩn giao diện & Thiết kế màn hình)
8. Unit Testing Check List & Final Check List (Danh mục kiểm thử)

---

## 2. Problem Definition (Định nghĩa bài toán)
**Nexus Communication System (NEXUS TELECOM)** là đơn vị cung cấp dịch vụ Viễn thông (Điện thoại cố định - Landline) và Dịch vụ Internet (Dial-Up & Broadband) trên phạm vi toàn lãnh thổ.
- **Hiện trạng (Existing Scenario)**:
  - Quản lý hồ sơ khách hàng, đơn đăng ký tại các Điểm giao dịch (Retail Shops), tồn kho thiết bị (Modem, Router) từ các Nhà cung cấp (Vendors), và việc tính cước trả sau hàng tháng thực hiện thủ công trên giấy tờ dẫn đến sai sót, thất lạc và chậm trễ.
- **Giải pháp đề xuất (Proposed Solution)**:
  - Xây dựng hệ thống Web trực tuyến tự động hóa toàn bộ quy trình từ khâu Đăng ký (cấp **Order ID 11 ký tự**), Khảo sát hạ tầng (**Feasibility Check**), Đấu nối & Cấp phát thiết bị (cấp **Account ID 16 ký tự**), Tính cước trả sau kèm chiết khấu mua chung (**Bulk/Corporate Discount**) & thuế dịch vụ (**12.24%**), đến Tra cứu nâng cao.

---

## 3. Customer Requirement Specification (CRS)

### 3.1. Phân hệ Khách hàng (Customer Portal - `/` & `/Home/Track`)
- Xem danh mục bảng giá 3 nhóm dịch vụ (**Broadband**, **Dial-Up**, **Landline**) kèm bảng tính thử chi phí trực tiếp.
- Đặt đơn đăng ký lắp đặt trực tuyến $\rightarrow$ Nhận mã **Order ID 11 ký tự**.
- Tra cứu trạng thái đơn hàng & hợp đồng bằng **Tìm kiếm nâng cao (Advanced Search)** theo 5 tiêu chí:
  1. Mã định danh (`Order ID` 11 ký tự hoặc `Account ID` 16 ký tự)
  2. Họ tên khách hàng (`Customer Name`)
  3. Số điện thoại liên hệ (`Contact Number`)
  4. Loại kết nối (`Connection Type`: `D`, `B`, `T`)
  5. Ngày / Khoảng thời gian đăng ký (`From Date` – `To Date`)
- Tự cập nhật thông tin liên hệ, đổi gói cước (`Plan Change`) và gửi phản hồi (`Customer Feedback`).

### 3.2. Hệ thống Quản trị Cấp cao Độc lập (`/Admin`)
- Đăng nhập riêng biệt tại `/Admin/Login`.
- Quản lý Gói cước (`ServicePlans`): Tìm kiếm, Thêm mới, Cập nhật giá/chu kỳ, Xóa/Ngưng gói cước.
- Quản lý Điểm giao dịch (`RetailShops`): Cấp mã vùng 3 chữ số (`028`, `024`, `023`, `029`...).
- Quản lý Kho thiết bị (`Equipments`) & Nhà cung cấp (`Vendors`).
- Quản lý Nhân sự (`Employees`) & Cấp quyền truy cập.

### 3.3. Cổng Vận hành Nghiệp vụ Nhân viên (`/Portal`)
- **Nhân viên Quầy giao dịch (`RetailEmployee`)**: Tạo đơn đăng ký tại quầy, theo dõi danh sách đơn hàng/kết nối/hóa đơn, thu tiền cước trực tiếp tại quầy.
- **Kỹ thuật viên (`Technical`)**: Khảo sát hạ tầng (`Feasibility Check`), nghiệm thu lắp đặt, xuất kho Modem/Router, kích hoạt hợp đồng (`Account ID` 16 ký tự), đổi trạng thái kết nối (`Active`, `TemporarilyInactive`, `PermanentlyInactive`).
- **Kế toán cước (`Accounts`)**: Tính cước trả sau (`Postpaid Bill`), áp dụng chiết khấu Bulk (`25%`–`100%`), cộng thuế `12.24%`, phát hành hóa đơn và gạch nợ.

---

## 4. Entity-Relationship Diagram (ERD - 9 Bảng CSDL SQL Server `NexusTelecomDB`)

```mermaid
erDiagram
    RetailShops ||--o{ Employees : "employs"
    RetailShops ||--o{ ServiceOrders : "receives"
    Vendors ||--o{ Equipments : "supplies"
    ServicePlans ||--o{ ServiceOrders : "selected_in"
    ServiceOrders ||--o| ConnectionAccounts : "activates"
    Equipments ||--o{ ConnectionAccounts : "installed_at"
    ConnectionAccounts ||--o{ Bills : "billed_to"
```

---

## 5. Algorithms (Thuật toán Cốt lõi trong `Services/NexusBusinessRules.cs`)

### 5.1. Thuật toán Sinh Mã Đơn Hàng (Order ID — 11 ký tự)
- **Công thức**: `[Prefix (1 ký tự: D/B/T)] + [Serial Number (10 chữ số, padding 0)]`
- **Ví dụ**: `B0000000001`, `D0000000002`, `T0000000003`.

### 5.2. Thuật toán Sinh Mã Hợp Đồng Kết Nối (Account ID — 16 ký tự)
- **Công thức**: `[Prefix (1 ký tự: D/B/T)] + [City Code (3 chữ số)] + [Serial Number (12 chữ số, padding 0)]`
- **Ví dụ**: `B028000000000001` (`B` = Broadband, `028` = TP.HCM, `000000000001` = Thuê bao số 1).

### 5.3. Thuật toán Tính Cước Trả Sau, Chiết Khấu Bulk & Thuế 12.24%
- **Chiết khấu theo số lượng kết nối ($N$)**:
  - $10 \le N \le 15 \Rightarrow 25\%$
  - $16 \le N \le 25 \Rightarrow 50\%$
  - $26 \le N \le 50 \Rightarrow 75\%$
  - $N > 50 \Rightarrow 100\%$
- **Công thức tính tổng hóa đơn**:
  $$\text{SubTotal} = (\text{Rental} + \text{Deposit}) \times \left(1 - \frac{\text{DiscountPercent}}{100}\right) + \text{UsageCharges} + \text{ReplacementCharge}$$
  $$\text{ServiceTax} = \text{SubTotal} \times 12.24\%$$
  $$\text{TotalAmount} = \text{SubTotal} + \text{ServiceTax}$$

---

## 6. Unit Testing & Final Check List

| Mã Test | Hạng mục Kiểm thử | Đầu vào (Input) | Kết quả Mong đợi (Expected Output) | Trạng thái |
| :--- | :--- | :--- | :--- | :--- |
| **UT-01** | Sinh mã Order ID 11 ký tự | Gói Broadband, STT = 1 | Mã sinh ra đúng 11 ký tự: `B0000000001` | PASS |
| **UT-02** | Sinh mã Account ID 16 ký tự | Broadband, Mã TP `028`, STT = 1 | Mã sinh ra đúng 16 ký tự: `B028000000000001` | PASS |
| **UT-03** | Chiết khấu Bulk/Corporate | Đăng ký `14` đường truyền | Giảm giá tự động `25%` trên cước và tiền đặt cọc | PASS |
| **UT-04** | Khảo sát & Trừ kho thiết bị | Kỹ thuật duyệt `Feasible` & Kích hoạt | Trạng thái đơn -> `Connected`, tồn kho Modem giảm đi `1` | PASS |
| **UT-05** | Tính hóa đơn & Thuế 12.24% | Kế toán xuất hóa đơn kỳ mới | Tự động cộng `12.24%` thuế dịch vụ và hiển thị công nợ | PASS |
| **UT-06** | Tìm kiếm nâng cao 5 tiêu chí | Lọc theo Mã, Tên, SĐT, Loại, Ngày | Trả về chính xác danh sách đơn hàng & hợp đồng khớp điều kiện | PASS |
| **UT-07** | Tách biệt Cổng Admin (`/Admin`) | Đăng nhập `/Admin/Login` | Mở giao diện Sidebar Admin riêng với đủ 5 phân trang quản trị | PASS |

