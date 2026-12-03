using Microsoft.EntityFrameworkCore;
using Npgsql;
using SwapIt.DAL;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using System;
using System.Threading.Tasks;
using Xunit;

namespace SwapIt.Tests.Data
{
    public class DependencyInjectionTests
    {
        [Fact]
        public void ResolveConnectionString_ConvertsPostgresUrl()
        {
            const string url = "postgresql://test%40user:p%40ss%3Aword@db.example.com:5433/swap%20it?sslmode=require&channel_binding=require";

            var resolved = DependencyInjection.ResolveConnectionString(url);
            var builder = new NpgsqlConnectionStringBuilder(resolved);

            Assert.Equal("db.example.com", builder.Host);
            Assert.Equal(5433, builder.Port);
            Assert.Equal("swap it", builder.Database);
            Assert.Equal("test@user", builder.Username);
            Assert.Equal("p@ss:word", builder.Password);
            Assert.Equal(SslMode.Require, builder.SslMode);
        }

        [Fact]
        public void ResolveConnectionString_ConvertsPostgresVerifyFullSslMode()
        {
            const string url = "postgres://postgres:password@localhost/SwapItDb?sslmode=verify-full";

            var builder = new NpgsqlConnectionStringBuilder(DependencyInjection.ResolveConnectionString(url));

            Assert.Equal(SslMode.VerifyFull, builder.SslMode);
        }

        [Fact]
        public void ResolveConnectionString_PreservesKeyValueConnectionString()
        {
            const string connectionString = "Host=localhost;Database=SwapItDb;Username=postgres;Password=postgres";

            Assert.Equal(connectionString, DependencyInjection.ResolveConnectionString(connectionString));
        }

        [Fact]
        public async Task SaveChangesAsync_NormalizesUnspecifiedDateTimesToUtc()
        {
            var databaseName = Guid.NewGuid().ToString();
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName)
                .Options;
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = "utc-test",
                FullName = "UTC Test",
                CreatedAt = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Unspecified),
                LockoutEnd = new DateTimeOffset(2025, 1, 2, 5, 4, 5, TimeSpan.FromHours(2))
            };

            await using (var context = new AppDbContext(options))
            {
                context.Users.Add(user);
                await context.SaveChangesAsync();
            }

            await using var reloadedContext = new AppDbContext(options);
            var savedUser = await reloadedContext.Users.SingleAsync();

            Assert.Equal(DateTimeKind.Utc, savedUser.CreatedAt.Kind);
            Assert.Equal(TimeSpan.Zero, savedUser.LockoutEnd!.Value.Offset);
            Assert.Equal(new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc), savedUser.LockoutEnd.Value.UtcDateTime);
        }
    }
}
