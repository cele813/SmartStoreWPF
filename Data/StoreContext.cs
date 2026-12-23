using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using StoreManagement.Data.Entities;

namespace StoreManagement.Data;

public partial class StoreContext : DbContext
{
    public StoreContext(DbContextOptions<StoreContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Account> Accounts { get; set; }

    public virtual DbSet<Category> Categories { get; set; }

    public virtual DbSet<Product> Products { get; set; }

    public virtual DbSet<Sale> Sales { get; set; }

    public virtual DbSet<SaleLine> SaleLines { get; set; }

    public virtual DbSet<StockHistory> StockHistories { get; set; }

    public virtual DbSet<Supplier> Suppliers { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__Accounts__3214EC07BE7B40FF");

            entity.HasIndex(e => e.NormalizedUsername, "UQ_Accounts_NormalizedUsername").IsUnique();

            entity.Property(e => e.FullName).HasMaxLength(120);
            entity.Property(e => e.NormalizedUsername).HasMaxLength(32);
            entity.Property(e => e.PasswordHash).HasMaxLength(256);
            entity.Property(e => e.Role).HasMaxLength(10);
            entity.Property(e => e.Username).HasMaxLength(32);
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__Categori__3214EC07952FA356");

            entity.HasIndex(e => e.Name, "UQ_Categories_Name").IsUnique();

            entity.Property(e => e.Name).HasMaxLength(100);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__Products__3214EC07F3E592FE");

            entity.HasIndex(e => e.Sku, "UQ_Products_Sku").IsUnique();

            entity.Property(e => e.Name).HasMaxLength(120);
            entity.Property(e => e.Sku).HasMaxLength(32);
            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18, 2)");
            entity.Property(e => e.Version)
                .IsRowVersion()
                .IsConcurrencyToken();

            entity.HasOne(d => d.Category).WithMany(p => p.Products)
                .HasForeignKey(d => d.CategoryId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Products_Categories");

            entity.HasOne(d => d.Supplier).WithMany(p => p.Products)
                .HasForeignKey(d => d.SupplierId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Products_Suppliers");
        });

        modelBuilder.Entity<Sale>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__Sales__3214EC073288A63A");

            entity.Property(e => e.Total).HasColumnType("decimal(18, 2)");

            entity.HasOne(d => d.Cashier).WithMany(p => p.Sales)
                .HasForeignKey(d => d.CashierId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Sales_Accounts");
        });

        modelBuilder.Entity<SaleLine>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__SaleLine__3214EC0761A618B8");

            entity.HasIndex(e => new { e.SaleId, e.ProductId }, "UQ_SaleLines_Sale_Product").IsUnique();

            entity.Property(e => e.UnitPrice).HasColumnType("decimal(18, 2)");

            entity.HasOne(d => d.Product).WithMany(p => p.SaleLines)
                .HasForeignKey(d => d.ProductId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_SaleLines_Products");

            entity.HasOne(d => d.Sale).WithMany(p => p.SaleLines)
                .HasForeignKey(d => d.SaleId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_SaleLines_Sales");
        });

        modelBuilder.Entity<StockHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__StockHis__3214EC07E7F12331");

            entity.ToTable("StockHistory");

            entity.HasIndex(e => new { e.ProductId, e.Id }, "IX_StockHistory_Product_Id").IsDescending(false, true);

            entity.Property(e => e.Reason).HasMaxLength(200);

            entity.HasOne(d => d.Account).WithMany(p => p.StockHistories)
                .HasForeignKey(d => d.AccountId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_StockHistory_Accounts");

            entity.HasOne(d => d.Product).WithMany(p => p.StockHistories)
                .HasForeignKey(d => d.ProductId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_StockHistory_Products");

            entity.HasOne(d => d.Sale).WithMany(p => p.StockHistories)
                .HasForeignKey(d => d.SaleId)
                .HasConstraintName("FK_StockHistory_Sales");
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__Supplier__3214EC073370A0CE");

            entity.HasIndex(e => e.Name, "UQ_Suppliers_Name").IsUnique();

            entity.Property(e => e.Contact).HasMaxLength(150);
            entity.Property(e => e.Name).HasMaxLength(100);
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
