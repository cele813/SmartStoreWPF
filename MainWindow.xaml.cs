using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using StoreManagement.Services;

namespace StoreManagement;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<CartLine> _cart = [];
    private StoreSession? _session;
    private int? _productId;
    private int? _lookupId;

    public MainWindow()
    {
        InitializeComponent();
        cartGrid.ItemsSource = new ListCollectionView(_cart);
        UpdateTotal();
    }

    private StoreSession Session => _session ?? throw new StoreRuleException("Vui lòng đăng nhập.");
    private bool EditingSuppliers => lookupType.SelectedIndex == 1;

    private void Window_Loaded(object sender, RoutedEventArgs e) => Run(RefreshLogin);

    private void RefreshLogin()
    {
        loginHint.Text = "Đăng nhập bằng tài khoản cửa hàng.";
        bool needsSetup = Accounts.NeedsSetup();
        signInButton.Visibility = needsSetup ? Visibility.Collapsed : Visibility.Visible;
        setupButton.Visibility = needsSetup ? Visibility.Visible : Visibility.Collapsed;
        setupNamePanel.Visibility = setupButton.Visibility;
        if (needsSetup)
            loginHint.Text = "Lần đầu sử dụng. Nhập tên đăng nhập, họ và tên, và mật khẩu để tạo tài khoản Admin.";
    }

    private void Setup_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        Accounts.CreateFirstAdmin(loginUsername.Text, setupFullName.Text, loginPassword.Password);
        setupFullName.Clear();
        loginPassword.Clear();
        RefreshLogin();
        Notify("Đã tạo tài khoản. Bạn có thể đăng nhập.");
    });

    private void SignIn_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        _session = Accounts.SignIn(loginUsername.Text, loginPassword.Password);
        loginPassword.Clear();
        RefreshWorkspace();
        loginPanel.Visibility = Visibility.Collapsed;
        workspacePanel.Visibility = Visibility.Visible;
    });

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        _session = null;
        workspacePanel.Visibility = Visibility.Collapsed;
        loginPanel.Visibility = Visibility.Visible;
        mainTabs.SelectedItem = null;
        _cart.Clear();
        UpdateTotal();
        ClearProduct();
        ClearLookup();
        stockDelta.Clear();
        stockReason.Clear();
        saleQuantity.Text = "1";
        accountGrid.ItemsSource = null;
        ClearAccount();
        loginUsername.Clear();
        loginPassword.Clear();
        Run(RefreshLogin);
        loginUsername.Focus();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Run(RefreshWorkspace);

    private void RefreshWorkspace()
    {
        var account = Session.CurrentAccount();
        sessionLabel.Text = $"{account.Username}  ·  {account.Role}";
        bool isAdmin = account.Role == Accounts.Admin;
        var adminTabs = new[] { dashboardTab, adminProductTab, stockTab, lookupTab, accountTab };
        productsTab.Visibility = newSaleTab.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
        foreach (TabItem tab in adminTabs)
            tab.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        if (mainTabs.SelectedItem is not TabItem { Visibility: Visibility.Visible })
            mainTabs.SelectedItem = isAdmin ? dashboardTab : productsTab;

        RefreshProducts();
        RefreshHistory(isAdmin);
        if (isAdmin)
        {
            RefreshDashboard();
            RefreshLookups();
            SetTableItems(accountGrid, Session.ListAccounts(), accountGridSearch);
            ClearAccount();
        }
        else
        {
            accountGrid.ItemsSource = null;
            lookupGrid.ItemsSource = null;
            ClearAccount();
        }
    }

    private void RefreshDashboard()
    {
        var summary = Session.GetDashboardSummary();
        dashboardRevenue.Text = summary.Revenue.ToString("N2");
        dashboardProducts.Text = summary.ProductCount.ToString("N0");
        dashboardCategories.Text = summary.CategoryCount.ToString("N0");
        dashboardSuppliers.Text = summary.SupplierCount.ToString("N0");
    }

    private void RefreshProducts()
    {
        var products = Session.Products();
        SetTableItems(productGrid, products, productGridSearch);
        saleProduct.ItemsSource = products;
        SetTableItems(editProductGrid, products, editProductGridSearch);
        SetTableItems(stockGrid, products, stockGridSearch);
        stockProduct.ItemsSource = products;
    }

    private void TableSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox search) return;

        DataGrid? grid = search.Name switch
        {
            nameof(productGridSearch) => productGrid,
            nameof(historyGridSearch) => historyGrid,
            nameof(editProductGridSearch) => editProductGrid,
            nameof(stockGridSearch) => stockGrid,
            nameof(lookupGridSearch) => lookupGrid,
            nameof(accountGridSearch) => accountGrid,
            _ => null
        };
        if (grid is not null)
            ApplyTableSearch(grid, search.Text);
    }

    private void ApplyTableSearch(DataGrid grid, string query)
    {
        if (grid.ItemsSource is not ListCollectionView view) return;

        string term = NormalizeSearchName(query.Trim());
        view.Filter = term.Length == 0 ? null : row => row switch
        {
            ProductRow product => MatchesName(product.Name, term),
            HistoryRow history => MatchesName(history.Product, term),
            SaleHistoryRow sale => MatchesName(sale.Product, term),
            LookupRow lookup => MatchesName(lookup.Name, term),
            AccountRow account => MatchesName(account.FullName, term) || MatchesName(account.Username, term),
            _ => false
        };

        if (grid.SelectedItem is null)
        {
            if (grid == editProductGrid && _productId.HasValue)
                ClearProduct();
            if (grid == lookupGrid && _lookupId.HasValue)
                ClearLookup();
        }
    }

    private static bool MatchesName(string name, string term) =>
        NormalizeSearchName(name).Contains(term, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeSearchName(string value)
    {
        var result = new StringBuilder(value.Length);
        foreach (char character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                continue;
            result.Append(character switch { 'đ' => 'd', 'Đ' => 'D', _ => character });
        }
        return result.ToString();
    }

    private void SetTableItems(DataGrid grid, System.Collections.IList items, TextBox search)
    {
        grid.ItemsSource = new ListCollectionView(items);
        ApplyTableSearch(grid, search.Text);
    }

    private void DataGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        var grid = (DataGrid)sender;
        string property = e.Column.SortMemberPath;
        if (string.IsNullOrEmpty(property) || !grid.Items.CanSort)
            return;

        e.Handled = true;
        var sorts = grid.Items.SortDescriptions;
        ListSortDirection? direction = ListSortDirection.Ascending;
        if (sorts.Count == 1 && sorts[0].PropertyName == property)
        {
            direction = sorts[0].Direction == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : null;
        }

        using (grid.Items.DeferRefresh())
        {
            sorts.Clear();
            if (direction.HasValue)
                sorts.Add(new SortDescription(property, direction.Value));
        }

        foreach (var column in grid.Columns)
            column.SortDirection = column == e.Column ? direction : null;
    }

    private void RefreshHistory(bool isAdmin)
    {
        var stockVisibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        var saleVisibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
        historyChangeColumn.Visibility = stockVisibility;
        historyBalanceColumn.Visibility = stockVisibility;
        historyChangeIdColumn.Visibility = stockVisibility;
        historySoldColumn.Visibility = saleVisibility;
        historySaleIdColumn.Visibility = saleVisibility;

        System.Collections.IList rows = isAdmin ? Session.History() : Session.SaleHistory();
        SetTableItems(historyGrid, rows, historyGridSearch);
    }

    private void AddToCart_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (saleProduct.SelectedItem is not ProductRow product)
            throw new StoreRuleException("Hãy chọn sản phẩm.");
        if (!int.TryParse(saleQuantity.Text, out int quantity) || quantity <= 0)
            throw new StoreRuleException("Số lượng phải là số nguyên dương.");
        if (quantity > product.StockQuantity)
            throw new StoreRuleException($"Sản phẩm chỉ còn {product.StockQuantity} trong kho.");

        var line = new CartLine(product.Id, product.Name, quantity, product.UnitPrice);
        var existing = _cart.FirstOrDefault(l => l.ProductId == product.Id);
        if (existing is null)
            _cart.Add(line);
        else
            _cart[_cart.IndexOf(existing)] = line;

        UpdateTotal();
    });

    private void RemoveFromCart_Click(object sender, RoutedEventArgs e)
    {
        if (cartGrid.SelectedItem is CartLine line)
            _cart.Remove(line);
        UpdateTotal();
    }

    private void CompleteSale_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (_cart.Count == 0)
            throw new StoreRuleException("Giỏ hàng đang trống.");
        if (!Confirm($"Xác nhận bán với tổng tiền {_cart.Sum(l => l.Subtotal):N2}?"))
            return;

        var receipt = Session.CompleteSale(_cart.ToList());
        _cart.Clear();
        UpdateTotal();
        Notify($"Đã tạo đơn #{receipt.Id}. Tổng tiền {receipt.Total:N2}.");
        RefreshProducts();
        RefreshHistory(isAdmin: false);
    });

    private void UpdateTotal() => saleTotal.Text = $"Tổng tiền  {_cart.Sum(l => l.Subtotal):N2}";

    private void Product_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (editProductGrid.SelectedItem is not ProductRow row) return;
        _productId = row.Id;
        editSku.Text = row.Sku;
        editProductName.Text = row.Name;
        editPrice.Text = row.UnitPrice.ToString("0.00", CultureInfo.CurrentCulture);
        editCategory.SelectedValue = row.CategoryId;
        editSupplier.SelectedValue = row.SupplierId;
    }

    private void ClearProduct_Click(object sender, RoutedEventArgs e) => ClearProduct();

    private void ClearProduct()
    {
        _productId = null;
        editProductGrid.SelectedItem = null;
        editSku.Clear();
        editProductName.Clear();
        editPrice.Clear();
        editCategory.SelectedIndex = -1;
        editSupplier.SelectedIndex = -1;
    }

    private void SaveProduct_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (editCategory.SelectedValue is not int categoryId || editSupplier.SelectedValue is not int supplierId)
            throw new StoreRuleException("Hãy chọn danh mục và nhà cung cấp. Có thể thêm chúng ở tab kế bên.");
        if (!decimal.TryParse(editPrice.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal price))
            throw new StoreRuleException("Đơn giá không hợp lệ.");

        Session.SaveProduct(_productId, editSku.Text, editProductName.Text, categoryId, supplierId, price);
        ClearProduct();
        RefreshProducts();
        RefreshDashboard();
        Notify("Đã lưu sản phẩm.");
    });

    private void DeleteProduct_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (_productId is not int id)
            throw new StoreRuleException("Hãy chọn sản phẩm cần xóa.");
        if (!Confirm("Xóa sản phẩm khỏi danh sách bán?")) return;
        Session.DeleteProduct(id);
        ClearProduct();
        RefreshProducts();
        RefreshDashboard();
    });

    private void AdjustStock_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (stockProduct.SelectedValue is not int productId || !int.TryParse(stockDelta.Text, out int delta))
            throw new StoreRuleException("Hãy chọn sản phẩm và nhập số lượng thay đổi.");
        Session.AdjustStock(productId, delta, stockReason.Text);
        stockDelta.Clear();
        stockReason.Clear();
        RefreshProducts();
        RefreshHistory(isAdmin: true);
        stockProduct.SelectedValue = productId;
        Notify("Đã cập nhật tồn kho.");
    });

    private void LookupType_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_session is not null) Run(RefreshLookups);
    }

    private void RefreshLookups()
    {
        var categories = Session.ListLookups(suppliers: false);
        var suppliers = Session.ListLookups(suppliers: true);
        var categoryId = editCategory.SelectedValue;
        var supplierId = editSupplier.SelectedValue;
        editCategory.ItemsSource = categories;
        editSupplier.ItemsSource = suppliers;
        editCategory.SelectedValue = categoryId;
        editSupplier.SelectedValue = supplierId;
        lookupContact.IsEnabled = EditingSuppliers;
        SetTableItems(lookupGrid, EditingSuppliers ? suppliers : categories, lookupGridSearch);
        ClearLookup();
    }

    private void Lookup_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (lookupGrid.SelectedItem is not LookupRow row) return;
        _lookupId = row.Id;
        lookupName.Text = row.Name;
        lookupContact.Text = row.Contact ?? "";
    }

    private void ClearLookup_Click(object sender, RoutedEventArgs e) => ClearLookup();

    private void ClearLookup()
    {
        _lookupId = null;
        lookupGrid.SelectedItem = null;
        lookupName.Clear();
        lookupContact.Clear();
    }

    private void SaveLookup_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        Session.SaveLookup(EditingSuppliers, _lookupId, lookupName.Text, lookupContact.Text);
        RefreshLookups();
        RefreshProducts();
        RefreshDashboard();
    });

    private void DeleteLookup_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (_lookupId is not int id)
            throw new StoreRuleException("Hãy chọn mục cần xóa.");
        if (!Confirm("Xóa mục đã chọn?")) return;
        Session.DeleteLookup(EditingSuppliers, id);
        RefreshLookups();
        RefreshDashboard();
    });

    private void Account_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ShowAccountForm(accountGrid.SelectedItem as AccountRow);
    }

    private void NewAccount_Click(object sender, RoutedEventArgs e)
    {
        ClearAccount();
        accountUsername.Focus();
    }

    private void ClearAccount()
    {
        if (accountGrid.SelectedItem is null)
            ShowAccountForm(null);
        else
            accountGrid.SelectedItem = null;
    }

    private void ShowAccountForm(AccountRow? account)
    {
        bool isEditing = account is not null;
        accountUsername.Text = account?.Username ?? "";
        accountUsername.IsReadOnly = isEditing;
        accountFullName.Text = account?.FullName ?? "";
        accountRole.SelectedValue = account?.Role ?? Accounts.Staff;
        accountActive.IsChecked = account?.IsActive ?? true;
        accountActive.IsEnabled = isEditing;
        accountPasswordLabel.Text = isEditing ? "Mật khẩu mới (tùy chọn)" : "Mật khẩu ban đầu";
        accountPassword.Clear();
    }

    private void SaveAccount_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (accountRole.SelectedValue is not string role)
            throw new StoreRuleException("Hãy chọn vai trò.");

        bool isEditing = accountGrid.SelectedItem is AccountRow;
        if (accountGrid.SelectedItem is AccountRow account)
        {
            Session.UpdateAccount(account.Id, accountFullName.Text, role,
                accountActive.IsChecked == true, accountPassword.Password);
        }
        else
        {
            Session.CreateAccount(accountUsername.Text, accountFullName.Text, accountPassword.Password, role);
        }

        ClearAccount();
        SetTableItems(accountGrid, Session.ListAccounts(), accountGridSearch);
        Notify(isEditing ? "Đã cập nhật tài khoản." : $"Đã tạo tài khoản {role}.");
    });

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (StoreRuleException ex)
        {
            MessageBox.Show(this, ex.Message, "Kiểm tra thao tác", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (DbUpdateConcurrencyException)
        {
            MessageBox.Show(this, "Dữ liệu vừa thay đổi. Hãy làm mới rồi thử lại.",
                "Xung đột dữ liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            var cause = ex.GetBaseException();
            string message = cause is SqlException sql
                ? sql.Number switch
                {
                    2601 or 2627 => "Dữ liệu bị trùng. Hãy dùng tên hoặc mã khác.",
                    547 => "Dữ liệu đang được sử dụng hoặc có giá trị không hợp lệ.",
                    1205 => "Có thao tác đồng thời. Hãy làm mới rồi thử lại.",
                    _ => sql.Message
                }
                : cause.Message;
            MessageBox.Show(this, message, "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "Xác nhận",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Notify(string message) => MessageBox.Show(this, message, "Thông báo",
        MessageBoxButton.OK, MessageBoxImage.Information);
}
