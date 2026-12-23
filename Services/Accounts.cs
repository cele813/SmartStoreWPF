using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StoreManagement.Data;
using StoreManagement.Data.Entities;

namespace StoreManagement.Services;

internal sealed class StoreRuleException(string message) : Exception(message);

internal sealed record AccountRow(int Id, string Username, string FullName, string Role, bool IsActive);

internal static class Accounts
{
    public const string Admin = "Admin";
    public const string Staff = "Staff";
    private static readonly PasswordHasher<Account> Hasher = new();

    public static async Task<bool> NeedsSetupAsync(CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        return !await db.Accounts.AsNoTracking().AnyAsync(ct);
    }

    public static async Task<StoreSession> SignInAsync(string username, string password, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        var account = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.NormalizedUsername == Normalize(username), ct);
        if (account is null || !account.IsActive ||
            Hasher.VerifyHashedPassword(account, account.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw new StoreRuleException("Sai tên đăng nhập, mật khẩu hoặc tài khoản đã bị khóa.");

        return new StoreSession(account.Id);
    }

    public static async Task CreateFirstAdminAsync(string username, string fullName, string password, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.Accounts.AnyAsync(ct))
            throw new StoreRuleException("Cửa hàng đã được thiết lập.");

        await AddAccountAsync(db, username, fullName, password, Admin, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    internal static async Task AddAccountAsync(StoreContext db, string username, string fullName, string password,
        string role, CancellationToken ct = default)
    {
        ValidateRole(role);
        username = username.Trim();
        if (username.Length is < 3 or > 32 || !username.All(c =>
                char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
            throw new StoreRuleException("Tên đăng nhập cần 3–32 ký tự gồm chữ cái, số, dấu chấm, gạch dưới hoặc gạch ngang.");

        string normalized = Normalize(username);
        if (await db.Accounts.AnyAsync(a => a.NormalizedUsername == normalized, ct))
            throw new StoreRuleException("Tên đăng nhập đã tồn tại.");

        var account = new Account
        {
            Username = username, NormalizedUsername = normalized,
            FullName = ValidateFullName(fullName),
            Role = role, IsActive = true
        };
        SetPassword(account, password);
        db.Accounts.Add(account);
    }

    internal static void SetPassword(Account account, string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 8 or > 128)
            throw new StoreRuleException("Mật khẩu cần 8–128 ký tự.");
        account.PasswordHash = Hasher.HashPassword(account, password);
    }

    internal static string ValidateFullName(string fullName)
    {
        fullName = fullName.Trim();
        if (fullName.Length is < 1 or > 120)
            throw new StoreRuleException("Họ và tên cần từ 1 đến 120 ký tự.");
        if (fullName.Any(c => !char.IsLetter(c) && c != ' '))
            throw new StoreRuleException("Họ và tên chỉ được chứa chữ cái và khoảng trắng");
        return fullName;
    }

    internal static void ValidateRole(string role)
    {
        if (role is not (Admin or Staff))
            throw new StoreRuleException("Vai trò không hợp lệ.");
    }

    private static string Normalize(string username) => username.Trim().ToUpperInvariant();
}

internal sealed partial class StoreSession(int accountId)
{
    public async Task<AccountRow> CurrentAccountAsync(CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        var account = await RequireAccountAsync(db, ct: ct);
        return new AccountRow(account.Id, account.Username, account.FullName, account.Role, account.IsActive);
    }

    public async Task<List<AccountRow>> ListAccountsAsync(CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await RequireAccountAsync(db, adminOnly: true, ct);
        return await db.Accounts.AsNoTracking().OrderBy(a => a.Username)
            .Select(a => new AccountRow(a.Id, a.Username, a.FullName, a.Role, a.IsActive))
            .ToListAsync(ct);
    }

    public async Task CreateAccountAsync(string username, string fullName, string password, string role, CancellationToken ct = default)
    {
        await using var db = StoreDatabase.Open();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await RequireAccountAsync(db, adminOnly: true, ct);
        await Accounts.AddAccountAsync(db, username, fullName, password, role, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task UpdateAccountAsync(int id, string fullName, string role, bool isActive, string newPassword, CancellationToken ct = default)
    {
        Accounts.ValidateRole(role);

        await using var db = StoreDatabase.Open();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var actor = await RequireAccountAsync(db, adminOnly: true, ct);

        if (actor.Id == id && (role != actor.Role || !isActive))
            throw new StoreRuleException("Bạn không thể đổi vai trò hoặc khóa tài khoản mình đang dùng.");

        var account = await db.Accounts.FindAsync([id], ct)
            ?? throw new StoreRuleException("Tài khoản không còn tồn tại.");
        account.FullName = Accounts.ValidateFullName(fullName);
        account.Role = role;
        account.IsActive = isActive;
        if (newPassword.Length != 0)
            Accounts.SetPassword(account, newPassword);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Account> RequireAccountAsync(StoreContext db, bool adminOnly = false, CancellationToken ct = default)
    {
        var account = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == accountId && a.IsActive, ct)
            ?? throw new StoreRuleException("Tài khoản không còn hoạt động. Vui lòng đăng xuất.");
        if (adminOnly && account.Role != Accounts.Admin)
            throw new StoreRuleException("Thao tác này yêu cầu quyền Admin.");
        return account;
    }
}
