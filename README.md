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

## Tính năng & kiến trúc

- **Phân quyền theo vai trò:** Hỗ trợ `Admin` (dashboard, sản phẩm, danh mục, nhà cung cấp, tồn kho, lịch sử kho, tài khoản) và `Staff` (xem sản phẩm, bán hàng, lịch sử bán hàng). Mật khẩu được băm bằng `PasswordHasher`.
- **Truy cập dữ liệu bất đồng bộ:** Các thao tác EF Core trong `Services/Accounts.cs` và `Services/Inventory.cs` sử dụng `async/await` (`CancellationToken`, `await using`) và `AsNoTracking()` cho các truy vấn chỉ đọc.
- **Giao diện WPF mượt và an toàn:** `MainWindow` điều phối tác vụ qua `RunAsync` để tránh đơ giao diện và chặn thao tác trùng khi đang xử lý; ô tìm kiếm lịch sử có debounce 300ms và tự hủy truy vấn cũ khi đổi điều kiện.
- **Phân trang lịch sử server-side:** Tab **History** sử dụng `PagedResult<T>` (`Skip`/`Take`, tùy chọn **20 / 50 / 100** dòng mỗi trang), hỗ trợ sắp xếp và tìm kiếm theo SKU hoặc tên sản phẩm bằng SQL Server collation `SQL_Latin1_General_CP1_CI_AI` (không phân biệt hoa/thường, dấu tiếng Việt và khớp `đ` ↔ `d`).

## Database First

**Database/Setup.sql** chứa schema, phần nâng cấp và dữ liệu demo. **Data/StoreContext.cs** và **Data/Entities/** ánh xạ bảng SQL Server. Để scaffold lại từ database đã thiết lập, dùng công cụ dotnet-ef tương thích EF Core 8. Lệnh dưới đây ghi đè các model đã sinh. Thay chuỗi kết nối bằng cấu hình của bạn.

    dotnet ef dbcontext scaffold "Server=(localdb)\MSSQLLocalDB;Database=StoreManagement;Trusted_Connection=True;TrustServerCertificate=True" Microsoft.EntityFrameworkCore.SqlServer --project StoreManagement.csproj --output-dir Data/Entities --context-dir Data --context StoreContext --no-onconfiguring --force
