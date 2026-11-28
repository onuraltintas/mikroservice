using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SiteManagement.Infrastructure;

public sealed class SiteManagementDbContextFactory : IDesignTimeDbContextFactory<SiteManagementDbContext>
{
    public SiteManagementDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("SITE_MANAGEMENT_CONNECTION_STRING")
            ?? "Host=localhost;Port=5436;Database=site_management;Username=site_management;Password=site_management_dev";

        var optionsBuilder = new DbContextOptionsBuilder<SiteManagementDbContext>();
        optionsBuilder.UseNpgsql(connectionString);
        return new SiteManagementDbContext(optionsBuilder.Options);
    }
}
