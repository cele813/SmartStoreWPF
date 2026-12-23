# StoreManagement

Ứng dụng WPF .NET 8 dùng SQL Server theo Database First.

## Chạy ứng dụng

1. Mở **StoreManagement.sln** trong Visual Studio.
2. Mở **Database/Setup.sql** trong SSMS và chạy trên SQL Server dùng cho ứng dụng. Script tạo database và schema, bổ sung cột FullName cho bản cũ, rồi nạp dữ liệu demo cho database trống hoặc mở rộng bộ demo cũ.
3. Kiểm tra **ConnectionStrings:Store** trong **appsettings.json** khớp với SQL Server vừa cài. 
4. Nhấn **F5**, hoặc chạy lệnh dưới đây từ thư mục chứa solution.

       dotnet run --project StoreManagement.csproj

## Dữ liệu demo

Bộ đầy đủ có 30 sản phẩm, 6 danh mục, 6 nhà cung cấp, 25 đơn bán, 74 dòng chi tiết đơn và 103 dòng lịch sử kho.

| Vai trò | Tên đăng nhập | Mật khẩu demo |
| --- | --- | --- |
| Admin | demo.admin | DemoAdmin@123 |
| Staff | demo.staff | DemoStaff@123 |

Script giữ tài khoản, mật khẩu, tồn kho và đơn hàng đã có. Lần chạy lại bỏ qua dữ liệu demo đã cài. Nếu database đã có dữ liệu riêng và chưa có bộ demo cũ, script chỉ cập nhật schema. Nếu bạn đã đổi mật khẩu demo, hãy dùng mật khẩu hiện tại.

Admin có thể quản lý tài khoản và chỉnh kho. Staff vào **New sale** để thử bán hàng và dùng **History** để xem các dòng đã bán. History của Admin hiển thị các biến động tồn kho.

## Tối ưu & tính năng mới

- **Truy vấn bất đồng bộ (`async/await`):** Toàn bộ thao tác EF Core trong `Services/Accounts.cs` và `Services/Inventory.cs` đã chuyển sang `AnyAsync`, `SingleOrDefaultAsync`, `ToListAsync`, `SumAsync`, `CountAsync`, `FindAsync`, `BeginTransactionAsync`, `SaveChangesAsync`, `CommitAsync` kèm `CancellationToken` và `await using`.
- **Tránh treo giao diện & thao tác trùng:** `MainWindow` chạy qua `RunAsync`, tự khóa thao tác khi đang xử lý (`_isBusy`) và dùng `DispatcherTimer` (debounce 300ms) + `CancellationTokenSource` để hủy truy vấn History cũ khi người dùng gõ tìm kiếm nhanh hoặc đổi trang.
- **Read-only với `AsNoTracking()`:** Áp dụng cho toàn bộ truy vấn chỉ đọc (`NeedsSetupAsync`, `SignInAsync`, `RequireAccountAsync`, `ListAccountsAsync`, `GetDashboardSummaryAsync`, `ProductsAsync`, `HistoryAsync`, `SaleHistoryAsync`, `ListLookupsAsync`).
- **Phân trang, tìm kiếm & sắp xếp server-side cho tab History:**
  - Dùng `PagedResult<T>` với `Skip`/`Take`, cho phép chọn **20 / 50 / 100** dòng mỗi trang và tự giới hạn về trang hợp lệ.
  - Tìm kiếm theo SKU hoặc tên sản phẩm bằng SQL Server collation `SQL_Latin1_General_CP1_CI_AI` (không phân biệt hoa/thường và dấu tiếng Việt, khớp cả `đ` ↔ `d`).
  - Hỗ trợ sắp xếp tăng/giảm dần trên máy chủ cho các cột của Admin và Staff.

### Kết quả đo hiệu năng (Benchmark)

Đo ở tầng service/EF Core bản `Release` trên database tạm chứa **50.103 dòng `StockHistory`** (chạy warm-up trước, lấy **median của 10 lần chạy**, `Stopwatch` + `GC.GetTotalAllocatedBytes(precise: true)`):

| Chỉ số | Trước (Sync, tải toàn bộ) | Sau (Async, `page 1/50`, `AsNoTracking`) | Cải thiện |
| --- | ---: | ---: | ---: |
| Số dòng trả về | 50.103 | 50 | −99,9% |
| Thời gian truy vấn (median) | 174,04 ms | 9,57 ms | nhanh hơn 18,19× (−94,5%) |
| RAM cấp phát (median) | 24,58 MB (25.174 KB) | 0,15 MB (155 KB) | giảm 162,43× (−99,4%) |

> *Ghi chú:* Mức giảm thời gian và RAM chủ yếu đến từ phân trang `Skip`/`Take` (vì các truy vấn projection sang DTO vốn không bị change-track); `AsNoTracking()` giúp rõ ý định read-only và tối ưu các truy vấn trả về entity như `Account`.

## Database First

**Database/Setup.sql** chứa schema, phần nâng cấp và dữ liệu demo. **Data/StoreContext.cs** và **Data/Entities/** ánh xạ bảng SQL Server. Để scaffold lại từ database đã thiết lập, dùng công cụ dotnet-ef tương thích EF Core 8. Lệnh dưới đây ghi đè các model đã sinh. Thay chuỗi kết nối bằng cấu hình của bạn.

    dotnet ef dbcontext scaffold "Server=(localdb)\MSSQLLocalDB;Database=StoreManagement;Trusted_Connection=True;TrustServerCertificate=True" Microsoft.EntityFrameworkCore.SqlServer --project StoreManagement.csproj --output-dir Data/Entities --context-dir Data --context StoreContext --no-onconfiguring --force
