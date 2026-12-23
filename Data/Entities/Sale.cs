using System;
using System.Collections.Generic;

namespace StoreManagement.Data.Entities;

public partial class Sale
{
    public int Id { get; set; }

    public DateTime SoldAtUtc { get; set; }

    public int CashierId { get; set; }

    public decimal Total { get; set; }

    public virtual Account Cashier { get; set; } = null!;

    public virtual ICollection<SaleLine> SaleLines { get; set; } = new List<SaleLine>();

    public virtual ICollection<StockHistory> StockHistories { get; set; } = new List<StockHistory>();
}
