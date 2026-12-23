using Microsoft.EntityFrameworkCore;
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
internal sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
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
    private const string SearchCollation = "SQL_Latin1_General_CP1_CI_AI";

    public async Task<DashboardSummary> GetDashboardSummaryAsync(CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);

        decimal revenue = await db.Sales.AsNoTracking().SumAsync(s => (decimal?)s.Total, ct) ?? 0m;
        int productCount = await db.Products.AsNoTracking().CountAsync(p => p.IsActive, ct);
        int categoryCount = await db.Categories.AsNoTracking().CountAsync(ct);
        int supplierCount = await db.Suppliers.AsNoTracking().CountAsync(ct);

        return new DashboardSummary(revenue, productCount, categoryCount, supplierCount);
    }

    public async Task<List<ProductRow>> ProductsAsync(CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, ct: ct);
        return await db.Products.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => new ProductRow(p.Id, p.Sku, p.Name, p.CategoryId, p.Category.Name,
                p.SupplierId, p.Supplier.Name, p.UnitPrice, p.StockQuantity))
            .ToListAsync(ct);
    }

    public async Task<PagedResult<HistoryRow>> HistoryAsync(int page, int pageSize,
        string? search = null, string? sortBy = null, bool sortDesc = true, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 200);

        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);

        var query = db.StockHistories.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(h =>
                EF.Functions.Collate(h.Product.Name, SearchCollation).Contains(term) ||
                EF.Functions.Collate(h.Product.Sku, SearchCollation).Contains(term));
        }

        int total = await query.CountAsync(ct);
        int totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        if (page > totalPages)
            page = totalPages;

        var ordered = (sortBy, sortDesc) switch
        {
            ("LocalTime", false) => query.OrderBy(h => h.ChangedAtUtc).ThenBy(h => h.Id),
            ("LocalTime", true) => query.OrderByDescending(h => h.ChangedAtUtc).ThenByDescending(h => h.Id),
            ("Sku", false) => query.OrderBy(h => h.Product.Sku).ThenByDescending(h => h.Id),
            ("Sku", true) => query.OrderByDescending(h => h.Product.Sku).ThenByDescending(h => h.Id),
            ("Product", false) => query.OrderBy(h => h.Product.Name).ThenByDescending(h => h.Id),
            ("Product", true) => query.OrderByDescending(h => h.Product.Name).ThenByDescending(h => h.Id),
            ("QuantityChange", false) => query.OrderBy(h => h.QuantityChange).ThenByDescending(h => h.Id),
            ("QuantityChange", true) => query.OrderByDescending(h => h.QuantityChange).ThenByDescending(h => h.Id),
            ("BalanceAfter", false) => query.OrderBy(h => h.BalanceAfter).ThenByDescending(h => h.Id),
            ("BalanceAfter", true) => query.OrderByDescending(h => h.BalanceAfter).ThenByDescending(h => h.Id),
            ("Reason", false) => query.OrderBy(h => h.Reason).ThenByDescending(h => h.Id),
            ("Reason", true) => query.OrderByDescending(h => h.Reason).ThenByDescending(h => h.Id),
            ("Username", false) => query.OrderBy(h => h.Account.Username).ThenByDescending(h => h.Id),
            ("Username", true) => query.OrderByDescending(h => h.Account.Username).ThenByDescending(h => h.Id),
            ("Id", false) => query.OrderBy(h => h.Id),
            _ => query.OrderByDescending(h => h.Id)
        };

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(h => new HistoryRow(h.Id, h.ChangedAtUtc, h.Product.Sku, h.Product.Name,
                h.QuantityChange, h.BalanceAfter, h.Reason, h.Account.Username, h.SaleId))
            .ToListAsync(ct);

        return new PagedResult<HistoryRow>(items, total, page, pageSize);
    }

    public async Task<PagedResult<SaleHistoryRow>> SaleHistoryAsync(int page, int pageSize,
        string? search = null, string? sortBy = null, bool sortDesc = true, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 200);

        await using var db = StoreDatabase.Open();
        var account = await RequireAccountAsync(db, ct: ct);
        if (account.Role != Accounts.Staff)
            throw new StoreRuleException("Lịch sử bán hàng dành cho tài khoản Staff.");

        var query = db.SaleLines.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(line =>
                EF.Functions.Collate(line.Product.Name, SearchCollation).Contains(term) ||
                EF.Functions.Collate(line.Product.Sku, SearchCollation).Contains(term));
        }

        int total = await query.CountAsync(ct);
        int totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        if (page > totalPages)
            page = totalPages;

        var ordered = (sortBy, sortDesc) switch
        {
            ("LocalTime", false) => query.OrderBy(l => l.Sale.SoldAtUtc).ThenBy(l => l.Id),
            ("LocalTime", true) => query.OrderByDescending(l => l.Sale.SoldAtUtc).ThenBy(l => l.Id),
            ("Sku", false) => query.OrderBy(l => l.Product.Sku).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("Sku", true) => query.OrderByDescending(l => l.Product.Sku).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("Product", false) => query.OrderBy(l => l.Product.Name).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("Product", true) => query.OrderByDescending(l => l.Product.Name).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("QuantitySold", false) => query.OrderBy(l => l.Quantity).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("QuantitySold", true) => query.OrderByDescending(l => l.Quantity).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("Username", false) => query.OrderBy(l => l.Sale.Cashier.Username).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("Username", true) => query.OrderByDescending(l => l.Sale.Cashier.Username).ThenByDescending(l => l.SaleId).ThenBy(l => l.Id),
            ("SaleId", false) => query.OrderBy(l => l.SaleId).ThenBy(l => l.Id),
            _ => query.OrderByDescending(l => l.SaleId).ThenBy(l => l.Id)
        };

        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(line => new SaleHistoryRow(line.Sale.SoldAtUtc, line.Product.Sku,
                line.Product.Name, line.Quantity,
                line.Sale.StockHistories.Where(h => h.ProductId == line.ProductId)
                    .OrderByDescending(h => h.Id).Select(h => h.Reason).FirstOrDefault() ?? "Bán hàng",
                line.Sale.Cashier.Username, line.SaleId))
            .ToListAsync(ct);

        return new PagedResult<SaleHistoryRow>(items, total, page, pageSize);
    }

    public async Task<List<LookupRow>> ListLookupsAsync(bool suppliers, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);
        return suppliers
            ? await db.Suppliers.AsNoTracking().OrderBy(s => s.Name)
                .Select(s => new LookupRow(s.Id, s.Name, s.Contact)).ToListAsync(ct)
            : await db.Categories.AsNoTracking().OrderBy(c => c.Name)
                .Select(c => new LookupRow(c.Id, c.Name, null)).ToListAsync(ct);
    }

    public async Task SaveLookupAsync(bool suppliers, int? id, string name, string contact, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);
        name = RequiredText(name, 100, "Tên");
        contact = contact.Trim();
        if (contact.Length > 150)
            throw new StoreRuleException("Thông tin liên hệ tối đa 150 ký tự.");

        if (suppliers)
        {
            var supplier = id is int key ? await db.Suppliers.FindAsync([key], ct) : new Supplier();
            if (supplier is null) throw new StoreRuleException("Nhà cung cấp không còn tồn tại.");
            supplier.Name = name;
            supplier.Contact = contact.Length == 0 ? null : contact;
            if (!id.HasValue) db.Suppliers.Add(supplier);
        }
        else
        {
            var category = id is int key ? await db.Categories.FindAsync([key], ct) : new Category();
            if (category is null) throw new StoreRuleException("Danh mục không còn tồn tại.");
            category.Name = name;
            if (!id.HasValue) db.Categories.Add(category);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLookupAsync(bool suppliers, int id, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);
        bool used = suppliers
            ? await db.Products.AnyAsync(p => p.SupplierId == id, ct)
            : await db.Products.AnyAsync(p => p.CategoryId == id, ct);
        if (used) throw new StoreRuleException("Mục này đã được dùng bởi sản phẩm và cần giữ để truy xuất lịch sử.");

        if (suppliers)
        {
            var supplier = await db.Suppliers.FindAsync([id], ct)
                ?? throw new StoreRuleException("Nhà cung cấp không còn tồn tại.");
            db.Suppliers.Remove(supplier);
        }
        else
        {
            var category = await db.Categories.FindAsync([id], ct)
                ?? throw new StoreRuleException("Danh mục không còn tồn tại.");
            db.Categories.Remove(category);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveProductAsync(int? id, string sku, string name, int categoryId, int supplierId,
        decimal price, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);
        sku = RequiredText(sku, 32, "Mã SKU");
        name = RequiredText(name, 120, "Tên sản phẩm");
        if (price < 0 || price > MaxMoney || decimal.Round(price, 2) != price)
            throw new StoreRuleException("Giá phải không âm, tối đa hai chữ số thập phân.");
        if (!await db.Categories.AnyAsync(c => c.Id == categoryId, ct) ||
            !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
            throw new StoreRuleException("Hãy chọn danh mục và nhà cung cấp hợp lệ.");

        var product = id is int key ? await FindProductAsync(db, key, ct) : new Product { IsActive = true };
        product.Sku = sku;
        product.Name = name;
        product.CategoryId = categoryId;
        product.SupplierId = supplierId;
        product.UnitPrice = price;
        if (!id.HasValue) db.Products.Add(product);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteProductAsync(int id, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);
        var product = await FindProductAsync(db, id, ct);
        if (product.StockQuantity != 0)
            throw new StoreRuleException("Hãy đưa tồn kho về 0 trước khi ngừng bán sản phẩm.");
        product.IsActive = false;
        await db.SaveChangesAsync(ct);
    }

    public async Task AdjustStockAsync(int productId, int delta, string reason, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        var actor = await RequireAccountAsync(db, adminOnly: true, ct);
        var product = await FindProductAsync(db, productId, ct);
        reason = RequiredText(reason, 200, "Ghi chú");
        long balance = (long)product.StockQuantity + delta;
        if (delta == 0 || balance < 0 || balance > int.MaxValue)
            throw new StoreRuleException("Thay đổi phải khác 0 và số tồn sau thay đổi phải hợp lệ.");

        product.StockQuantity = (int)balance;
        db.StockHistories.Add(StockEntry(product, actor.Id, delta, reason, DateTime.UtcNow));
        await db.SaveChangesAsync(ct);
    }

    public async Task<Receipt> CompleteSaleAsync(IReadOnlyCollection<CartLine> cart, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        var actor = await RequireAccountAsync(db, ct: ct);
        if (actor.Role != Accounts.Staff)
            throw new StoreRuleException("Chỉ tài khoản Staff được tạo đơn bán.");

        if (cart.Count == 0 || cart.Any(l => l.Quantity <= 0) ||
            cart.Select(l => l.ProductId).Distinct().Count() != cart.Count)
            throw new StoreRuleException("Giỏ hàng trống hoặc có dòng không hợp lệ.");

        var sale = new Sale { CashierId = actor.Id, SoldAtUtc = DateTime.UtcNow };
        db.Sales.Add(sale);
        foreach (var item in cart.OrderBy(l => l.ProductId))
        {
            var product = await FindProductAsync(db, item.ProductId, ct);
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
        await db.SaveChangesAsync(ct);
        return new Receipt(sale.Id, sale.Total);
    }

    private static StockHistory StockEntry(Product product, int accountId, int delta, string reason, DateTime time)
        => new()
        {
            ProductId = product.Id, AccountId = accountId, QuantityChange = delta,
            BalanceAfter = product.StockQuantity, Reason = reason, ChangedAtUtc = time
        };

    private static async Task<Product> FindProductAsync(StoreContext db, int id, CancellationToken ct)
        => await db.Products.SingleOrDefaultAsync(p => p.Id == id && p.IsActive, ct)
            ?? throw new StoreRuleException("Sản phẩm không còn bán.");

    private static string RequiredText(string value, int maxLength, string label)
    {
        value = value.Trim();
        if (value.Length == 0 || value.Length > maxLength)
            throw new StoreRuleException($"{label} cần từ 1 đến {maxLength} ký tự.");
        return value;
    }
}
