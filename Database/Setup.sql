USE master;
GO
IF DB_ID(N'StoreManagement') IS NULL
    CREATE DATABASE [StoreManagement];
GO
USE [StoreManagement];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF DB_NAME() <> N'StoreManagement'
    THROW 50000, 'Incorrect target database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @SetupLock int;
    EXEC @SetupLock = sys.sp_getapplock
        @Resource = N'StoreManagement.Setup', @LockMode = N'Exclusive',
        @LockOwner = N'Transaction', @LockTimeout = 10000;
    IF @SetupLock < 0
        THROW 50001, 'Could not acquire setup lock.', 1;

    DECLARE @TableCount int = (
        SELECT COUNT(*) FROM sys.tables
        WHERE schema_id = SCHEMA_ID(N'dbo') AND name IN
            (N'Accounts', N'Categories', N'Suppliers', N'Products',
             N'Sales', N'SaleLines', N'StockHistory'));
    IF @TableCount NOT IN (0, 7)
        THROW 50002, 'Incomplete StoreManagement schema.', 1;

    IF @TableCount = 0
    BEGIN
        CREATE TABLE dbo.Accounts (
            Id int IDENTITY PRIMARY KEY,
            Username nvarchar(32) NOT NULL,
            FullName nvarchar(120) NOT NULL,
            NormalizedUsername nvarchar(32) NOT NULL,
            PasswordHash nvarchar(256) NOT NULL,
            Role nvarchar(10) NOT NULL,
            IsActive bit NOT NULL,
            CONSTRAINT UQ_Accounts_NormalizedUsername UNIQUE (NormalizedUsername),
            CONSTRAINT CK_Accounts_Role CHECK (Role IN (N'Admin', N'Staff'))
        );

        CREATE TABLE dbo.Categories (
            Id int IDENTITY PRIMARY KEY,
            Name nvarchar(100) NOT NULL,
            CONSTRAINT UQ_Categories_Name UNIQUE (Name)
        );

        CREATE TABLE dbo.Suppliers (
            Id int IDENTITY PRIMARY KEY,
            Name nvarchar(100) NOT NULL,
            Contact nvarchar(150) NULL,
            CONSTRAINT UQ_Suppliers_Name UNIQUE (Name)
        );

        CREATE TABLE dbo.Products (
            Id int IDENTITY PRIMARY KEY,
            Sku nvarchar(32) NOT NULL,
            Name nvarchar(120) NOT NULL,
            CategoryId int NOT NULL,
            SupplierId int NOT NULL,
            UnitPrice decimal(18,2) NOT NULL,
            StockQuantity int NOT NULL,
            IsActive bit NOT NULL,
            Version rowversion NOT NULL,
            CONSTRAINT UQ_Products_Sku UNIQUE (Sku),
            CONSTRAINT FK_Products_Categories FOREIGN KEY (CategoryId) REFERENCES dbo.Categories (Id),
            CONSTRAINT FK_Products_Suppliers FOREIGN KEY (SupplierId) REFERENCES dbo.Suppliers (Id),
            CONSTRAINT CK_Products_Price CHECK (UnitPrice >= 0),
            CONSTRAINT CK_Products_Stock CHECK (StockQuantity >= 0)
        );

        CREATE TABLE dbo.Sales (
            Id int IDENTITY PRIMARY KEY,
            SoldAtUtc datetime2 NOT NULL,
            CashierId int NOT NULL,
            Total decimal(18,2) NOT NULL,
            CONSTRAINT FK_Sales_Accounts FOREIGN KEY (CashierId) REFERENCES dbo.Accounts (Id),
            CONSTRAINT CK_Sales_Total CHECK (Total >= 0)
        );

        CREATE TABLE dbo.SaleLines (
            Id int IDENTITY PRIMARY KEY,
            SaleId int NOT NULL,
            ProductId int NOT NULL,
            Quantity int NOT NULL,
            UnitPrice decimal(18,2) NOT NULL,
            CONSTRAINT UQ_SaleLines_Sale_Product UNIQUE (SaleId, ProductId),
            CONSTRAINT FK_SaleLines_Sales FOREIGN KEY (SaleId) REFERENCES dbo.Sales (Id),
            CONSTRAINT FK_SaleLines_Products FOREIGN KEY (ProductId) REFERENCES dbo.Products (Id),
            CONSTRAINT CK_SaleLines_Quantity CHECK (Quantity > 0),
            CONSTRAINT CK_SaleLines_Price CHECK (UnitPrice >= 0)
        );

        CREATE TABLE dbo.StockHistory (
            Id int IDENTITY PRIMARY KEY,
            ProductId int NOT NULL,
            AccountId int NOT NULL,
            SaleId int NULL,
            ChangedAtUtc datetime2 NOT NULL,
            QuantityChange int NOT NULL,
            BalanceAfter int NOT NULL,
            Reason nvarchar(200) NOT NULL,
            CONSTRAINT FK_StockHistory_Products FOREIGN KEY (ProductId) REFERENCES dbo.Products (Id),
            CONSTRAINT FK_StockHistory_Accounts FOREIGN KEY (AccountId) REFERENCES dbo.Accounts (Id),
            CONSTRAINT FK_StockHistory_Sales FOREIGN KEY (SaleId) REFERENCES dbo.Sales (Id),
            CONSTRAINT CK_StockHistory_Change CHECK (QuantityChange <> 0),
            CONSTRAINT CK_StockHistory_Balance CHECK (BalanceAfter >= 0)
        );
        CREATE INDEX IX_StockHistory_Product_Id ON dbo.StockHistory (ProductId, Id DESC);

    END;

    IF COL_LENGTH(N'dbo.Accounts', N'FullName') IS NULL
    BEGIN
        ALTER TABLE dbo.Accounts ADD FullName nvarchar(120) NULL;
        EXEC sys.sp_executesql N'
            UPDATE dbo.Accounts
            SET FullName = CASE NormalizedUsername
                WHEN N''DEMO.ADMIN'' THEN N''Quản trị viên mẫu''
                WHEN N''DEMO.STAFF'' THEN N''Nhân viên mẫu''
                ELSE Username END
            WHERE FullName IS NULL;
            ALTER TABLE dbo.Accounts ALTER COLUMN FullName nvarchar(120) NOT NULL;';
    END;

    -- Install the original sample only into an empty store.
    IF NOT EXISTS (SELECT 1 FROM dbo.Accounts)
       AND NOT EXISTS (SELECT 1 FROM dbo.Categories)
       AND NOT EXISTS (SELECT 1 FROM dbo.Suppliers)
       AND NOT EXISTS (SELECT 1 FROM dbo.Products)
    BEGIN
        EXEC sys.sp_executesql N'
            INSERT dbo.Accounts (Username, FullName, NormalizedUsername, PasswordHash, Role, IsActive)
            VALUES
                (N''demo.admin'', N''Quản trị viên mẫu'', N''DEMO.ADMIN'', N''AQAAAAIAAYagAAAAECj9brzRkVcZgJcZY23tcRinMggFhSnEZsRNiffYHQAfbPpFdX7CfJmDFPsYTFC9lg=='', N''Admin'', 1),
                (N''demo.staff'', N''Nhân viên mẫu'', N''DEMO.STAFF'', N''AQAAAAIAAYagAAAAEH3u9tKQtNSQ4DXlLyrCJxosjN/K2ABUB9soVZ5e71XXSbgxUWW4wl5LYOnrqUdbLg=='', N''Staff'', 1);

            DECLARE @AdminId int = (SELECT Id FROM dbo.Accounts WHERE NormalizedUsername = N''DEMO.ADMIN'');
            DECLARE @StaffId int = (SELECT Id FROM dbo.Accounts WHERE NormalizedUsername = N''DEMO.STAFF'');
            DECLARE @Now datetime2 = SYSUTCDATETIME();
            DECLARE @OpeningAt datetime2 = DATEADD(day, -2, @Now);
            DECLARE @SoldAt datetime2 = DATEADD(day, -1, @Now);

            INSERT dbo.Categories (Name)
            VALUES (N''Đồ uống''), (N''Đồ ăn nhẹ''), (N''Văn phòng phẩm'');

            INSERT dbo.Suppliers (Name, Contact)
            VALUES
                (N''Nhà cung cấp An Phát'', N''anphat@example.test''),
                (N''Nhà cung cấp Minh Tâm'', N''minhtam@example.test''),
                (N''Nhà cung cấp Tân Việt'', N''tanviet@example.test'');

            INSERT dbo.Products (Sku, Name, CategoryId, SupplierId, UnitPrice, StockQuantity, IsActive)
            SELECT item.Sku, item.Name, c.Id, s.Id, item.UnitPrice, item.StockQuantity, 1
            FROM (VALUES
                (N''DEMO-001'', N''Nước suối 500 ml'', N''Đồ uống'', N''Nhà cung cấp An Phát'', 7000.00, 40),
                (N''DEMO-002'', N''Trà chanh'', N''Đồ uống'', N''Nhà cung cấp An Phát'', 12000.00, 25),
                (N''DEMO-003'', N''Bánh quy bơ'', N''Đồ ăn nhẹ'', N''Nhà cung cấp Minh Tâm'', 18000.00, 18),
                (N''DEMO-004'', N''Khoai tây lát'', N''Đồ ăn nhẹ'', N''Nhà cung cấp Minh Tâm'', 15000.00, 12),
                (N''DEMO-005'', N''Bút bi xanh'', N''Văn phòng phẩm'', N''Nhà cung cấp Tân Việt'', 5000.00, 30),
                (N''DEMO-006'', N''Vở 80 trang'', N''Văn phòng phẩm'', N''Nhà cung cấp Tân Việt'', 10000.00, 0)
            ) AS item(Sku, Name, Category, Supplier, UnitPrice, StockQuantity)
            JOIN dbo.Categories AS c ON c.Name = item.Category
            JOIN dbo.Suppliers AS s ON s.Name = item.Supplier;

            INSERT dbo.StockHistory (ProductId, AccountId, ChangedAtUtc, QuantityChange, BalanceAfter, Reason)
            SELECT Id, @AdminId, @OpeningAt, StockQuantity, StockQuantity, N''Nhập tồn đầu kỳ''
            FROM dbo.Products
            WHERE StockQuantity > 0;

            DECLARE @DemoLines TABLE (ProductId int PRIMARY KEY, Quantity int NOT NULL, UnitPrice decimal(18,2) NOT NULL);

            INSERT @DemoLines (ProductId, Quantity, UnitPrice)
            SELECT p.Id, item.Quantity, p.UnitPrice
            FROM (VALUES (N''DEMO-001'', 2), (N''DEMO-003'', 1)) AS item(Sku, Quantity)
            JOIN dbo.Products AS p ON p.Sku = item.Sku;

            INSERT dbo.Sales (SoldAtUtc, CashierId, Total)
            SELECT @SoldAt, @StaffId, SUM(Quantity * UnitPrice) FROM @DemoLines;

            DECLARE @SaleId int = CONVERT(int, SCOPE_IDENTITY());

            INSERT dbo.SaleLines (SaleId, ProductId, Quantity, UnitPrice)
            SELECT @SaleId, ProductId, Quantity, UnitPrice FROM @DemoLines;

            UPDATE p SET p.StockQuantity = p.StockQuantity - l.Quantity
            FROM dbo.Products AS p
            JOIN @DemoLines AS l ON l.ProductId = p.Id;

            INSERT dbo.StockHistory (ProductId, AccountId, SaleId, ChangedAtUtc, QuantityChange, BalanceAfter, Reason)
            SELECT p.Id, @StaffId, @SaleId, @SoldAt, -l.Quantity, p.StockQuantity, N''Bán hàng''
            FROM @DemoLines AS l
            JOIN dbo.Products AS p ON p.Id = l.ProductId;

        ';
    END;

    -- Extend a demo store without resetting existing products, passwords or orders.
    IF NOT EXISTS (SELECT 1 FROM sys.extended_properties
                   WHERE class = 0 AND name = N'StoreManagement.DemoSeed.V2')
       AND EXISTS (SELECT 1 FROM dbo.Accounts WHERE NormalizedUsername = N'DEMO.ADMIN' AND Role = N'Admin')
       AND EXISTS (SELECT 1 FROM dbo.Accounts WHERE NormalizedUsername = N'DEMO.STAFF' AND Role = N'Staff')
       AND EXISTS (SELECT 1 FROM dbo.Products WHERE Sku = N'DEMO-001')
    BEGIN
        DECLARE @AdminId int = (SELECT Id FROM dbo.Accounts WHERE NormalizedUsername = N'DEMO.ADMIN');
        DECLARE @StaffId int = (SELECT Id FROM dbo.Accounts WHERE NormalizedUsername = N'DEMO.STAFF');
        DECLARE @Now datetime2 = SYSUTCDATETIME();

        DECLARE @Catalog TABLE (
            SeedNo int PRIMARY KEY, Name nvarchar(120), Category nvarchar(100),
            Supplier nvarchar(100), Price decimal(18,2)
        );
        INSERT @Catalog VALUES
            (1, N'Trà đào', N'Đồ uống', N'Nhà cung cấp An Phát', 8000),
            (2, N'Trà xanh mật ong', N'Đồ uống', N'Nhà cung cấp An Phát', 15500),
            (3, N'Nước cam', N'Đồ uống', N'Nhà cung cấp An Phát', 23000),
            (4, N'Nước dừa', N'Đồ uống', N'Nhà cung cấp An Phát', 30500),
            (5, N'Bánh gạo', N'Đồ ăn nhẹ', N'Nhà cung cấp Minh Tâm', 20500),
            (6, N'Hạt điều rang', N'Đồ ăn nhẹ', N'Nhà cung cấp Minh Tâm', 28000),
            (7, N'Bánh mì bơ', N'Đồ ăn nhẹ', N'Nhà cung cấp Minh Tâm', 35500),
            (8, N'Kẹo bạc hà', N'Đồ ăn nhẹ', N'Nhà cung cấp Minh Tâm', 10500),
            (9, N'Bút chì 2B', N'Văn phòng phẩm', N'Nhà cung cấp Tân Việt', 33000),
            (10, N'Thước 20 cm', N'Văn phòng phẩm', N'Nhà cung cấp Tân Việt', 8000),
            (11, N'Sổ tay A6', N'Văn phòng phẩm', N'Nhà cung cấp Tân Việt', 15500),
            (12, N'Tẩy trắng', N'Văn phòng phẩm', N'Nhà cung cấp Tân Việt', 23000),
            (13, N'Khăn lau đa năng', N'Đồ gia dụng', N'Nhà cung cấp Bình Minh', 13000),
            (14, N'Túi rác cuộn', N'Đồ gia dụng', N'Nhà cung cấp Bình Minh', 20500),
            (15, N'Móc treo nhựa', N'Đồ gia dụng', N'Nhà cung cấp Bình Minh', 28000),
            (16, N'Miếng rửa chén', N'Đồ gia dụng', N'Nhà cung cấp Bình Minh', 35500),
            (17, N'Xà phòng dịu nhẹ', N'Chăm sóc cá nhân', N'Nhà cung cấp Hòa An', 25500),
            (18, N'Kem đánh răng bạc hà', N'Chăm sóc cá nhân', N'Nhà cung cấp Hòa An', 33000),
            (19, N'Khăn giấy bỏ túi', N'Chăm sóc cá nhân', N'Nhà cung cấp Hòa An', 8000),
            (20, N'Nước rửa tay', N'Chăm sóc cá nhân', N'Nhà cung cấp Hòa An', 15500),
            (21, N'Mì sợi khô', N'Thực phẩm khô', N'Nhà cung cấp Nam Phương', 38000),
            (22, N'Yến mạch cán', N'Thực phẩm khô', N'Nhà cung cấp Nam Phương', 13000),
            (23, N'Bún gạo khô', N'Thực phẩm khô', N'Nhà cung cấp Nam Phương', 20500),
            (24, N'Muối tinh', N'Thực phẩm khô', N'Nhà cung cấp Nam Phương', 28000);

        INSERT dbo.Categories (Name)
        SELECT DISTINCT item.Category FROM @Catalog AS item
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Categories AS c WHERE c.Name = item.Category);

        INSERT dbo.Suppliers (Name)
        SELECT DISTINCT item.Supplier FROM @Catalog AS item
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Suppliers AS s WHERE s.Name = item.Supplier);

        DECLARE @Added TABLE (Id int PRIMARY KEY, Sku nvarchar(32));
        INSERT dbo.Products (Sku, Name, CategoryId, SupplierId, UnitPrice, StockQuantity, IsActive)
        OUTPUT inserted.Id, inserted.Sku INTO @Added
        SELECT CONCAT(N'DEMO-V2-', item.SeedNo), item.Name, c.Id, s.Id, item.Price, 100, 1
        FROM @Catalog AS item
        JOIN dbo.Categories AS c ON c.Name = item.Category
        JOIN dbo.Suppliers AS s ON s.Name = item.Supplier
        WHERE NOT EXISTS (SELECT 1 FROM dbo.Products AS p WHERE p.Sku = CONCAT(N'DEMO-V2-', item.SeedNo));

        INSERT dbo.StockHistory (ProductId, AccountId, ChangedAtUtc, QuantityChange, BalanceAfter, Reason)
        SELECT Id, @AdminId, DATEADD(day, -31, @Now), 100, 100, N'Nhập tồn đầu kỳ'
        FROM @Added;

        DECLARE @OrderNo int = 1;
        DECLARE @Lines TABLE (ProductId int PRIMARY KEY, Quantity int, UnitPrice decimal(18,2));
        WHILE @OrderNo <= 24
        BEGIN
            DELETE FROM @Lines;
            INSERT @Lines
            SELECT p.Id, 1 + ((@OrderNo + lineOffsets.OffsetNo) % 4), p.UnitPrice
            FROM (VALUES (0), (7), (14)) AS lineOffsets(OffsetNo)
            JOIN @Added AS added
                ON added.Sku = CONCAT(N'DEMO-V2-', 1 + ((@OrderNo - 1 + lineOffsets.OffsetNo) % 24))
            JOIN dbo.Products AS p ON p.Id = added.Id;

            IF EXISTS (SELECT 1 FROM @Lines)
            BEGIN
                DECLARE @SoldAt datetime2 = DATEADD(day, @OrderNo - 30, @Now);
                INSERT dbo.Sales (SoldAtUtc, CashierId, Total)
                SELECT @SoldAt, @StaffId, SUM(Quantity * UnitPrice) FROM @Lines;
                DECLARE @SaleId int = CONVERT(int, SCOPE_IDENTITY());

                INSERT dbo.SaleLines (SaleId, ProductId, Quantity, UnitPrice)
                SELECT @SaleId, ProductId, Quantity, UnitPrice FROM @Lines;

                UPDATE p SET StockQuantity = p.StockQuantity - line.Quantity
                FROM dbo.Products AS p JOIN @Lines AS line ON line.ProductId = p.Id;

                INSERT dbo.StockHistory
                    (ProductId, AccountId, SaleId, ChangedAtUtc, QuantityChange, BalanceAfter, Reason)
                SELECT p.Id, @StaffId, @SaleId, @SoldAt, -line.Quantity, p.StockQuantity, N'Bán hàng'
                FROM @Lines AS line JOIN dbo.Products AS p ON p.Id = line.ProductId;
            END;
            SET @OrderNo += 1;
        END;

        EXEC sys.sp_addextendedproperty @name = N'StoreManagement.DemoSeed.V2', @value = 1;
        PRINT N'Expanded demo data installed.';
    END
    ELSE
        PRINT N'Expanded demo data already installed or this is a non-demo database.';

    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
GO
