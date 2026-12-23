using StoreManagement.Data;
using StoreManagement.Data.Entities;

namespace StoreManagement.Services;

internal sealed record LookupRow(int Id, string Name, string? Contact = null);
internal sealed record ProductRow(int Id, string Sku, string Name, int CategoryId, string Category,
    int SupplierId, string Supplier, decimal UnitPrice, int StockQuantity);
internal sealed record HistoryRow(int Id, DateTime ChangedAtUtc, string Sku, string Product, int QuantityChange,
    int BalanceAfter, string Reason, string Username, int? SaleId)
{
    public DateTime LocalTime => DateTime.SpecifyKind(ChangedAtUtc, DateTimeKind.Utc).ToLocalTime();
}
internal sealed record SaleHistoryRow(DateTime SoldAtUtc, string Sku, string Product,
    int QuantitySold, string Reason, string Username, int SaleId)
{
    public DateTime LocalTime => DateTime.SpecifyKind(SoldAtUtc, DateTimeKind.Utc).ToLocalTime();
}

internal sealed record CartLine(int ProductId, string Product, int Quantity, decimal UnitPrice)
{
    public decimal Subtotal => Quantity * UnitPrice;
}
internal sealed record Receipt(int Id, decimal Total);
internal sealed record DashboardSummary(decimal Revenue, int ProductCount, int CategoryCount, int SupplierCount);

internal sealed partial class StoreSession
{
    private const decimal MaxMoney = 9999999999999999.99m;

    public DashboardSummary GetDashboardSummary()
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);

        return new DashboardSummary(
            db.Sales.Sum(s => (decimal?)s.Total) ?? 0m,
            db.Products.Count(p => p.IsActive),
            db.Categories.Count(),
            db.Suppliers.Count());
    }

    public List<ProductRow> Products()
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db);
        return db.Products.Where(p => p.IsActive).OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new ProductRow(p.Id, p.Sku, p.Name, p.CategoryId, p.Category.Name,
                p.SupplierId, p.Supplier.Name, p.UnitPrice, p.StockQuantity)).ToList();
    }

    public List<HistoryRow> History()
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        return db.StockHistories.OrderByDescending(h => h.Id)
            .Select(h => new HistoryRow(h.Id, h.ChangedAtUtc, h.Product.Sku, h.Product.Name,
                h.QuantityChange, h.BalanceAfter, h.Reason, h.Account.Username, h.SaleId)).ToList();
    }

    public List<SaleHistoryRow> SaleHistory()
    {
        using var db = StoreDatabase.Open();
        var account = RequireAccount(db);
        if (account.Role != Accounts.Staff)
            throw new StoreRuleException("Lịch sử bán hàng dành cho tài khoản Staff.");
        return db.SaleLines.OrderByDescending(line => line.SaleId).ThenBy(line => line.Id)
            .Select(line => new SaleHistoryRow(line.Sale.SoldAtUtc, line.Product.Sku,
                line.Product.Name, line.Quantity,
                line.Sale.StockHistories.Where(h => h.ProductId == line.ProductId)
                    .OrderByDescending(h => h.Id).Select(h => h.Reason).FirstOrDefault() ?? "Bán hàng",
                line.Sale.Cashier.Username, line.SaleId))
            .ToList();
    }

    public List<LookupRow> ListLookups(bool suppliers)
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        return suppliers
            ? db.Suppliers.OrderBy(s => s.Name).Select(s => new LookupRow(s.Id, s.Name, s.Contact)).ToList()
            : db.Categories.OrderBy(c => c.Name).Select(c => new LookupRow(c.Id, c.Name, null)).ToList();
    }

    public void SaveLookup(bool suppliers, int? id, string name, string contact)
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        name = RequiredText(name, 100, "Tên");
        contact = contact.Trim();
        if (contact.Length > 150)
            throw new StoreRuleException("Thông tin liên hệ tối đa 150 ký tự.");

        if (suppliers)
        {
            var supplier = id is int key ? db.Suppliers.Find(key) : new Supplier();
            if (supplier is null) throw new StoreRuleException("Nhà cung cấp không còn tồn tại.");
            supplier.Name = name;
            supplier.Contact = contact.Length == 0 ? null : contact;
            if (!id.HasValue) db.Suppliers.Add(supplier);
        }
        else
        {
            var category = id is int key ? db.Categories.Find(key) : new Category();
            if (category is null) throw new StoreRuleException("Danh mục không còn tồn tại.");
            category.Name = name;
            if (!id.HasValue) db.Categories.Add(category);
        }
        db.SaveChanges();
    }

    public void DeleteLookup(bool suppliers, int id)
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        bool used = suppliers ? db.Products.Any(p => p.SupplierId == id) : db.Products.Any(p => p.CategoryId == id);
        if (used) throw new StoreRuleException("Mục này đã được dùng bởi sản phẩm và cần giữ để truy xuất lịch sử.");

        if (suppliers)
        {
            var supplier = db.Suppliers.Find(id) ?? throw new StoreRuleException("Nhà cung cấp không còn tồn tại.");
            db.Suppliers.Remove(supplier);
        }
        else
        {
            var category = db.Categories.Find(id) ?? throw new StoreRuleException("Danh mục không còn tồn tại.");
            db.Categories.Remove(category);
        }
        db.SaveChanges();
    }

    public void SaveProduct(int? id, string sku, string name, int categoryId, int supplierId, decimal price)
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        sku = RequiredText(sku, 32, "Mã SKU");
        name = RequiredText(name, 120, "Tên sản phẩm");
        if (price < 0 || price > MaxMoney || decimal.Round(price, 2) != price)
            throw new StoreRuleException("Giá phải không âm, tối đa hai chữ số thập phân.");
        if (!db.Categories.Any(c => c.Id == categoryId) || !db.Suppliers.Any(s => s.Id == supplierId))
            throw new StoreRuleException("Hãy chọn danh mục và nhà cung cấp hợp lệ.");

        var product = id is int key ? FindProduct(db, key) : new Product { IsActive = true };
        product.Sku = sku;
        product.Name = name;
        product.CategoryId = categoryId;
        product.SupplierId = supplierId;
        product.UnitPrice = price;
        if (!id.HasValue) db.Products.Add(product);
        db.SaveChanges();
    }

    public void DeleteProduct(int id)
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        var product = FindProduct(db, id);
        if (product.StockQuantity != 0)
            throw new StoreRuleException("Hãy đưa tồn kho về 0 trước khi ngừng bán sản phẩm.");
        product.IsActive = false;
        db.SaveChanges();
    }

    public void AdjustStock(int productId, int delta, string reason)
    {
        using var db = StoreDatabase.Open();
        var actor = RequireAccount(db, adminOnly: true);
        var product = FindProduct(db, productId);
        reason = RequiredText(reason, 200, "Ghi chú");
        long balance = (long)product.StockQuantity + delta;
        if (delta == 0 || balance < 0 || balance > int.MaxValue)
            throw new StoreRuleException("Thay đổi phải khác 0 và số tồn sau thay đổi phải hợp lệ.");

        product.StockQuantity = (int)balance;
        db.StockHistories.Add(StockEntry(product, actor.Id, delta, reason, DateTime.UtcNow));
        db.SaveChanges();
    }

    public Receipt CompleteSale(IReadOnlyCollection<CartLine> cart)
    {
        using var db = StoreDatabase.Open();
        var actor = RequireAccount(db);
        if (actor.Role != Accounts.Staff)
            throw new StoreRuleException("Chỉ tài khoản Staff được tạo đơn bán.");

        if (cart.Count == 0 || cart.Any(l => l.Quantity <= 0) ||
            cart.Select(l => l.ProductId).Distinct().Count() != cart.Count)
            throw new StoreRuleException("Giỏ hàng trống hoặc có dòng không hợp lệ.");

        var sale = new Sale { CashierId = actor.Id, SoldAtUtc = DateTime.UtcNow };
        db.Sales.Add(sale);
        foreach (var item in cart.OrderBy(l => l.ProductId))
        {
            var product = FindProduct(db, item.ProductId);
            if (product.UnitPrice != item.UnitPrice)
                throw new StoreRuleException($"Giá {product.Name} đã đổi. Hãy cập nhật lại sản phẩm trong giỏ.");
            if (item.Quantity > product.StockQuantity)
                throw new StoreRuleException($"{product.Name} chỉ còn {product.StockQuantity} sản phẩm.");

            decimal subtotal = item.Quantity * product.UnitPrice;
            if (subtotal > MaxMoney - sale.Total)
                throw new StoreRuleException("Tổng tiền vượt quá giới hạn.");
            sale.Total += subtotal;
            db.SaleLines.Add(new SaleLine
            {
                Sale = sale, ProductId = product.Id, Quantity = item.Quantity, UnitPrice = product.UnitPrice
            });

            product.StockQuantity -= item.Quantity;
            var history = StockEntry(product, actor.Id, -item.Quantity, "Bán hàng", sale.SoldAtUtc);
            history.Sale = sale;
            db.StockHistories.Add(history);
        }

        // SQL Server commits all inserts and rowversion-checked stock updates together.
        db.SaveChanges();
        return new Receipt(sale.Id, sale.Total);
    }

    private static StockHistory StockEntry(Product product, int accountId, int delta, string reason, DateTime time)
        => new()
        {
            ProductId = product.Id, AccountId = accountId, QuantityChange = delta,
            BalanceAfter = product.StockQuantity, Reason = reason, ChangedAtUtc = time
        };

    private static Product FindProduct(StoreContext db, int id)
        => db.Products.SingleOrDefault(p => p.Id == id && p.IsActive)
            ?? throw new StoreRuleException("Sản phẩm không còn bán.");

    private static string RequiredText(string value, int maxLength, string label)
    {
        value = value.Trim();
        if (value.Length == 0 || value.Length > maxLength)
            throw new StoreRuleException($"{label} cần từ 1 đến {maxLength} ký tự.");
        return value;
    }
}
