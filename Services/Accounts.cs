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

    public static bool NeedsSetup()
    {
        using var db = StoreDatabase.Open();
        return !db.Accounts.Any();
    }

    public static StoreSession SignIn(string username, string password)
    {
        using var db = StoreDatabase.Open();
        var account = db.Accounts.SingleOrDefault(a => a.NormalizedUsername == Normalize(username));
        if (account is null || !account.IsActive ||
            Hasher.VerifyHashedPassword(account, account.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw new StoreRuleException("Sai tên đăng nhập, mật khẩu hoặc tài khoản đã bị khóa.");

        return new StoreSession(account.Id);
    }

    public static void CreateFirstAdmin(string username, string fullName, string password)
    {
        using var db = StoreDatabase.Open();
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        if (db.Accounts.Any())
            throw new StoreRuleException("Cửa hàng đã được thiết lập.");

        AddAccount(db, username, fullName, password, Admin);
        db.SaveChanges();
        transaction.Commit();
    }

    internal static void AddAccount(StoreContext db, string username, string fullName, string password, string role)
    {
        ValidateRole(role);
        username = username.Trim();
        if (username.Length is < 3 or > 32 || !username.All(c =>
                char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
            throw new StoreRuleException("Tên đăng nhập cần 3–32 ký tự gồm chữ cái, số, dấu chấm, gạch dưới hoặc gạch ngang.");

        string normalized = Normalize(username);
        if (db.Accounts.Any(a => a.NormalizedUsername == normalized))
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
    public AccountRow CurrentAccount()
    {
        using var db = StoreDatabase.Open();
        var account = RequireAccount(db);
        return new AccountRow(account.Id, account.Username, account.FullName, account.Role, account.IsActive);
    }

    public List<AccountRow> ListAccounts()
    {
        using var db = StoreDatabase.Open();
        RequireAccount(db, adminOnly: true);
        return db.Accounts.OrderBy(a => a.Username)
            .Select(a => new AccountRow(a.Id, a.Username, a.FullName, a.Role, a.IsActive)).ToList();
    }

    public void CreateAccount(string username, string fullName, string password, string role)
    {
        using var db = StoreDatabase.Open();
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        RequireAccount(db, adminOnly: true);
        Accounts.AddAccount(db, username, fullName, password, role);
        db.SaveChanges();
        transaction.Commit();
    }

    public void UpdateAccount(int id, string fullName, string role, bool isActive, string newPassword)
    {
        Accounts.ValidateRole(role);

        using var db = StoreDatabase.Open();
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        var actor = RequireAccount(db, adminOnly: true);

        if (actor.Id == id && (role != actor.Role || !isActive))
            throw new StoreRuleException("Bạn không thể đổi vai trò hoặc khóa tài khoản mình đang dùng.");

        var account = db.Accounts.Find(id)
            ?? throw new StoreRuleException("Tài khoản không còn tồn tại.");
        account.FullName = Accounts.ValidateFullName(fullName);
        account.Role = role;
        account.IsActive = isActive;
        if (newPassword.Length != 0)
            Accounts.SetPassword(account, newPassword);
        db.SaveChanges();
        transaction.Commit();
    }

    private Account RequireAccount(StoreContext db, bool adminOnly = false)
    {
        var account = db.Accounts.SingleOrDefault(a => a.Id == accountId && a.IsActive)
            ?? throw new StoreRuleException("Tài khoản không còn hoạt động. Vui lòng đăng xuất.");
        if (adminOnly && account.Role != Accounts.Admin)
            throw new StoreRuleException("Thao tác này yêu cầu quyền Admin.");
        return account;
    }
}
