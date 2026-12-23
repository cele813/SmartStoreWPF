using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using StoreManagement.Services;

namespace StoreManagement;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<CartLine> _cart = [];
    private readonly DispatcherTimer _historySearchTimer;
    private CancellationTokenSource? _historyCts;
    private StoreSession? _session;
    private bool _isBusy;
    private bool _isAdminSession;
    private int? _productId;
    private int? _lookupId;
    private int _historyPage = 1;
    private int _historyTotalPages = 1;
    private int _historyPageSize = 50;
    private string? _historySortBy;
    private bool _historySortDesc = true;

    public MainWindow()
    {
        InitializeComponent();
        cartGrid.ItemsSource = new ListCollectionView(_cart);
        _historySearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _historySearchTimer.Tick += HistorySearchTimer_Tick;
        UpdateTotal();
    }

    protected override void OnClosed(EventArgs e)
    {
        CancelHistoryRequest();
        base.OnClosed(e);
    }

    private StoreSession Session => _session ?? throw new StoreRuleException("Vui lòng đăng nhập.");
    private bool EditingSuppliers => lookupType.SelectedIndex == 1;

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await RunAsync(RefreshLoginAsync);

    private async Task RefreshLoginAsync()
    {
        loginHint.Text = "Đăng nhập bằng tài khoản cửa hàng.";
        bool needsSetup = await Accounts.NeedsSetupAsync();
        signInButton.Visibility = needsSetup ? Visibility.Collapsed : Visibility.Visible;
        setupButton.Visibility = needsSetup ? Visibility.Visible : Visibility.Collapsed;
        setupNamePanel.Visibility = setupButton.Visibility;
        if (needsSetup)
            loginHint.Text = "Lần đầu sử dụng. Nhập tên đăng nhập, họ và tên, và mật khẩu để tạo tài khoản Admin.";
    }

    private async void Setup_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        await Accounts.CreateFirstAdminAsync(loginUsername.Text, setupFullName.Text, loginPassword.Password);
        setupFullName.Clear();
        loginPassword.Clear();
        await RefreshLoginAsync();
        Notify("Đã tạo tài khoản. Bạn có thể đăng nhập.");
    });

    private async void SignIn_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        _session = await Accounts.SignInAsync(loginUsername.Text, loginPassword.Password);
        loginPassword.Clear();
        await RefreshWorkspaceAsync();
        loginPanel.Visibility = Visibility.Collapsed;
        workspacePanel.Visibility = Visibility.Visible;
    });

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        CancelHistoryRequest();
        _session = null;
        _isAdminSession = false;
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
        _historyPage = 1;
        _historyTotalPages = 1;
        _historySortBy = null;
        _historySortDesc = true;
        foreach (var column in historyGrid.Columns)
            column.SortDirection = null;
        historyGrid.ItemsSource = null;
        historyGridSearch.Clear();
        historyPageInfo.Text = "";
        historyLoadingText.Text = "";
        loginUsername.Clear();
        loginPassword.Clear();
        await RunAsync(RefreshLoginAsync);
        loginUsername.Focus();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RunAsync(RefreshWorkspaceAsync);

    private async Task RefreshWorkspaceAsync()
    {
        var account = await Session.CurrentAccountAsync();
        sessionLabel.Text = $"{account.Username}  ·  {account.Role}";
        bool isAdmin = account.Role == Accounts.Admin;
        _isAdminSession = isAdmin;
        var adminTabs = new[] { dashboardTab, adminProductTab, stockTab, lookupTab, accountTab };
        productsTab.Visibility = newSaleTab.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
        foreach (TabItem tab in adminTabs)
            tab.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        if (mainTabs.SelectedItem is not TabItem { Visibility: Visibility.Visible })
            mainTabs.SelectedItem = isAdmin ? dashboardTab : productsTab;

        await RefreshProductsAsync();
        await RefreshHistoryAsync(isAdmin);
        if (isAdmin)
        {
            await RefreshDashboardAsync();
            await RefreshLookupsAsync();
            SetTableItems(accountGrid, await Session.ListAccountsAsync(), accountGridSearch);
            ClearAccount();
        }
        else
        {
            accountGrid.ItemsSource = null;
            lookupGrid.ItemsSource = null;
            ClearAccount();
        }
    }

    private async Task RefreshDashboardAsync()
    {
        var summary = await Session.GetDashboardSummaryAsync();
        dashboardRevenue.Text = summary.Revenue.ToString("N2");
        dashboardProducts.Text = summary.ProductCount.ToString("N0");
        dashboardCategories.Text = summary.CategoryCount.ToString("N0");
        dashboardSuppliers.Text = summary.SupplierCount.ToString("N0");
    }

    private async Task RefreshProductsAsync()
    {
        var products = await Session.ProductsAsync();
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

    private async void HistoryGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        string property = e.Column.SortMemberPath;
        if (string.IsNullOrEmpty(property) || _session is null)
            return;
        if (!_isAdminSession && property == nameof(SaleHistoryRow.Reason))
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;
        ListSortDirection? direction = ListSortDirection.Ascending;
        if (_historySortBy == property)
            direction = _historySortDesc ? null : ListSortDirection.Descending;

        _historySortBy = direction.HasValue ? property : null;
        _historySortDesc = direction != ListSortDirection.Ascending;
        foreach (var column in historyGrid.Columns)
            column.SortDirection = column == e.Column ? direction : null;

        _historyPage = 1;
        await LoadHistoryAsync(_isAdminSession);
    }

    private void HistorySearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _session is null) return;
        _historySearchTimer.Stop();
        _historySearchTimer.Start();
    }

    private async void HistorySearchTimer_Tick(object? sender, EventArgs e)
    {
        _historySearchTimer.Stop();
        if (_session is null) return;
        _historyPage = 1;
        await LoadHistoryAsync(_isAdminSession);
    }

    private async void HistoryPageSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _session is null) return;
        if (historyPageSize.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Content?.ToString(), out int size))
        {
            _historyPageSize = size;
            _historyPage = 1;
            await LoadHistoryAsync(_isAdminSession);
        }
    }

    private async void HistoryPrev_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _historyPage <= 1) return;
        _historyPage--;
        await LoadHistoryAsync(_isAdminSession);
    }

    private async void HistoryNext_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _historyPage >= _historyTotalPages) return;
        _historyPage++;
        await LoadHistoryAsync(_isAdminSession);
    }

    private async Task RefreshHistoryAsync(bool isAdmin, bool resetPage = false)
    {
        var stockVisibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        var saleVisibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;
        historyChangeColumn.Visibility = stockVisibility;
        historyBalanceColumn.Visibility = stockVisibility;
        historyChangeIdColumn.Visibility = stockVisibility;
        historySoldColumn.Visibility = saleVisibility;
        historySaleIdColumn.Visibility = saleVisibility;

        if (resetPage)
            _historyPage = 1;

        await LoadHistoryAsync(isAdmin);
    }

    private async Task LoadHistoryAsync(bool isAdmin)
    {
        if (_session is null) return;

        CancelHistoryRequest();
        var cts = new CancellationTokenSource();
        _historyCts = cts;
        string? search = historyGridSearch.Text;
        int page = _historyPage;
        int pageSize = _historyPageSize;
        string? sortBy = _historySortBy;
        bool sortDesc = _historySortDesc;

        historyLoadingText.Text = "Đang tải...";
        historyPrevButton.IsEnabled = false;
        historyNextButton.IsEnabled = false;

        try
        {
            if (isAdmin)
            {
                var result = await _session.HistoryAsync(page, pageSize, search, sortBy, sortDesc, cts.Token);
                if (cts.IsCancellationRequested || _session is null) return;
                historyGrid.ItemsSource = result.Items;
                UpdateHistoryPager(result.Page, result.TotalPages, result.TotalCount);
            }
            else
            {
                var result = await _session.SaleHistoryAsync(page, pageSize, search, sortBy, sortDesc, cts.Token);
                if (cts.IsCancellationRequested || _session is null) return;
                historyGrid.ItemsSource = result.Items;
                UpdateHistoryPager(result.Page, result.TotalPages, result.TotalCount);
            }
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua khi người dùng chuyển trang hoặc gõ tìm kiếm mới.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
                ShowError(ex);
        }
        finally
        {
            if (_historyCts == cts)
            {
                historyLoadingText.Text = "";
                historyPrevButton.IsEnabled = _historyPage > 1;
                historyNextButton.IsEnabled = _historyPage < _historyTotalPages;
                _historyCts = null;
            }
            cts.Dispose();
        }
    }

    private void UpdateHistoryPager(int page, int totalPages, int totalCount)
    {
        _historyPage = page;
        _historyTotalPages = totalPages;
        historyPageInfo.Text = $"Trang {page:N0} / {totalPages:N0}  ·  Tổng {totalCount:N0} dòng";
    }

    private void CancelHistoryRequest()
    {
        _historySearchTimer.Stop();
        if (_historyCts is not null)
        {
            _historyCts.Cancel();
            _historyCts = null;
        }
    }

    private async void AddToCart_Click(object sender, RoutedEventArgs e) => await RunAsync(() =>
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
        return Task.CompletedTask;
    });

    private void RemoveFromCart_Click(object sender, RoutedEventArgs e)
    {
        if (cartGrid.SelectedItem is CartLine line)
            _cart.Remove(line);
        UpdateTotal();
    }

    private async void CompleteSale_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_cart.Count == 0)
            throw new StoreRuleException("Giỏ hàng đang trống.");
        if (!Confirm($"Xác nhận bán với tổng tiền {_cart.Sum(l => l.Subtotal):N2}?"))
            return;

        var receipt = await Session.CompleteSaleAsync(_cart.ToList());
        _cart.Clear();
        UpdateTotal();
        Notify($"Đã tạo đơn #{receipt.Id}. Tổng tiền {receipt.Total:N2}.");
        await RefreshProductsAsync();
        await RefreshHistoryAsync(isAdmin: false, resetPage: true);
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

    private async void SaveProduct_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (editCategory.SelectedValue is not int categoryId || editSupplier.SelectedValue is not int supplierId)
            throw new StoreRuleException("Hãy chọn danh mục và nhà cung cấp. Có thể thêm chúng ở tab kế bên.");
        if (!decimal.TryParse(editPrice.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal price))
            throw new StoreRuleException("Đơn giá không hợp lệ.");

        await Session.SaveProductAsync(_productId, editSku.Text, editProductName.Text, categoryId, supplierId, price);
        ClearProduct();
        await RefreshProductsAsync();
        await RefreshDashboardAsync();
        Notify("Đã lưu sản phẩm.");
    });

    private async void DeleteProduct_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_productId is not int id)
            throw new StoreRuleException("Hãy chọn sản phẩm cần xóa.");
        if (!Confirm("Xóa sản phẩm khỏi danh sách bán?")) return;
        await Session.DeleteProductAsync(id);
        ClearProduct();
        await RefreshProductsAsync();
        await RefreshDashboardAsync();
    });

    private async void AdjustStock_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (stockProduct.SelectedValue is not int productId || !int.TryParse(stockDelta.Text, out int delta))
            throw new StoreRuleException("Hãy chọn sản phẩm và nhập số lượng thay đổi.");
        await Session.AdjustStockAsync(productId, delta, stockReason.Text);
        stockDelta.Clear();
        stockReason.Clear();
        await RefreshProductsAsync();
        await RefreshHistoryAsync(isAdmin: true, resetPage: true);
        stockProduct.SelectedValue = productId;
        Notify("Đã cập nhật tồn kho.");
    });

    private async void LookupType_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_session is not null) await RunAsync(RefreshLookupsAsync);
    }

    private async Task RefreshLookupsAsync()
    {
        var categories = await Session.ListLookupsAsync(suppliers: false);
        var suppliers = await Session.ListLookupsAsync(suppliers: true);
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

    private async void SaveLookup_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        await Session.SaveLookupAsync(EditingSuppliers, _lookupId, lookupName.Text, lookupContact.Text);
        await RefreshLookupsAsync();
        await RefreshProductsAsync();
        await RefreshDashboardAsync();
    });

    private async void DeleteLookup_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (_lookupId is not int id)
            throw new StoreRuleException("Hãy chọn mục cần xóa.");
        if (!Confirm("Xóa mục đã chọn?")) return;
        await Session.DeleteLookupAsync(EditingSuppliers, id);
        await RefreshLookupsAsync();
        await RefreshDashboardAsync();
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

    private async void SaveAccount_Click(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        if (accountRole.SelectedValue is not string role)
            throw new StoreRuleException("Hãy chọn vai trò.");

        bool isEditing = accountGrid.SelectedItem is AccountRow;
        if (accountGrid.SelectedItem is AccountRow account)
        {
            await Session.UpdateAccountAsync(account.Id, accountFullName.Text, role,
                accountActive.IsChecked == true, accountPassword.Password);
        }
        else
        {
            await Session.CreateAccountAsync(accountUsername.Text, accountFullName.Text, accountPassword.Password, role);
        }

        ClearAccount();
        SetTableItems(accountGrid, await Session.ListAccountsAsync(), accountGridSearch);
        Notify(isEditing ? "Đã cập nhật tài khoản." : $"Đã tạo tài khoản {role}.");
    });

    private void SetBusyState(bool busy)
    {
        loginPanel.IsEnabled = !busy;
        workspacePanel.IsEnabled = !busy;
        Mouse.OverrideCursor = busy ? Cursors.Wait : null;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_isBusy) return;
        _isBusy = true;
        SetBusyState(true);
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua thao tác đã bị hủy.
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            SetBusyState(false);
            _isBusy = false;
        }
    }

    private void ShowError(Exception ex)
    {
        switch (ex)
        {
            case StoreRuleException rule:
                MessageBox.Show(this, rule.Message, "Kiểm tra thao tác", MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
            case DbUpdateConcurrencyException:
                MessageBox.Show(this, "Dữ liệu vừa thay đổi. Hãy làm mới rồi thử lại.",
                    "Xung đột dữ liệu", MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
            default:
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
                break;
        }
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "Xác nhận",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Notify(string message) => MessageBox.Show(this, message, "Thông báo",
        MessageBoxButton.OK, MessageBoxImage.Information);
}
