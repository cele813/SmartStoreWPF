using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using StoreManagement.Data;

namespace StoreManagement.Services;

internal static class StoreDatabase
{
    public static StoreContext Open()
    {
        var settings = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .Build();
        var connection = settings.GetConnectionString("Store")
            ?? throw new InvalidOperationException("Thiếu cấu hình ConnectionStrings:Store.");
        return new StoreContext(new DbContextOptionsBuilder<StoreContext>()
            .UseSqlServer(connection).Options);
    }
}
