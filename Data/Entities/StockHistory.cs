using System;
using System.Collections.Generic;

namespace StoreManagement.Data.Entities;

public partial class StockHistory
{
    public int Id { get; set; }

    public int ProductId { get; set; }

    public int AccountId { get; set; }

    public int? SaleId { get; set; }

    public DateTime ChangedAtUtc { get; set; }

    public int QuantityChange { get; set; }

    public int BalanceAfter { get; set; }

    public string Reason { get; set; } = null!;

    public virtual Account Account { get; set; } = null!;

    public virtual Product Product { get; set; } = null!;

    public virtual Sale? Sale { get; set; }
}
