using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using SwapIt.DAL.Repositories.Implementations;
using SwapIt.DAL.Repositories.Interfaces;
using System;

namespace SwapIt.DAL
{
    /// <summary>
    /// Service registration extensions for the Data Access Layer (SwapIt.DAL).
    /// Registers AppDbContext, ASP.NET Core Identity stores, repositories, UnitOfWork, and DbSeeder.
    /// </summary>
    public static class DependencyInjection
    {
        /// <summary>
        /// Registers data access services reading connection strings from IConfiguration.
        /// </summary>
        public static IServiceCollection AddDataAccess(this IServiceCollection services, IConfiguration configuration)
        {
            var rawConnectionString = configuration.GetConnectionString("DefaultConnection")
                ?? "Host=localhost;Port=5432;Database=SwapItDb;Username=postgres;Password=postgres";

            var connectionString = ResolveConnectionString(rawConnectionString);

            return services.AddDataAccess(connectionString);
        }

        /// <summary>
        /// Registers DbContext, Identity stores, repositories, and UnitOfWork using the specified connection string.
        /// </summary>
        public static IServiceCollection AddDataAccess(this IServiceCollection services, string connectionString)
        {
            var resolvedConnectionString = ResolveConnectionString(connectionString);

            services.AddDbContext<AppDbContext>(options =>
            {
                options.UseNpgsql(resolvedConnectionString);
            });

            // Identity stores registration for DAL models (ApplicationUser and IdentityRole<Guid>)
            services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequireDigit = false;
                options.Password.RequiredLength = 6;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = false;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

            // Scoped Repositories: one repository instance per HTTP request scope
            services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
            services.AddScoped<IListingRepository, ListingRepository>();
            services.AddScoped<IOrderRepository, OrderRepository>();
            services.AddScoped<ISwapOrderRepository, SwapOrderRepository>();
            services.AddScoped<ISwapProposalRepository, SwapProposalRepository>();
            services.AddScoped<INotificationRepository, NotificationRepository>();
            services.AddScoped<IAddressRepository, AddressRepository>();
            services.AddScoped<IFavoriteRepository, FavoriteRepository>();
            services.AddScoped<IReviewRepository, ReviewRepository>();
            services.AddScoped<IAuditLogRepository, AuditLogRepository>();
            services.AddScoped<ISettingsRepository, SettingsRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();

            // Scoped Unit of Work: coordinates repository transactions per HTTP request
            services.AddScoped<IUnitOfWork, UnitOfWork>();

            // Database Seeder
            services.AddScoped<DbSeeder>();

            return services;
        }

        public static string ResolveConnectionString(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                return connectionString;
            }

            var isPostgresUrl = connectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
                                connectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);
            if (!isPostgresUrl)
            {
                return connectionString;
            }

            if (!Uri.TryCreate(connectionString, UriKind.Absolute, out var databaseUri))
            {
                throw new ArgumentException("The PostgreSQL URL is invalid.", nameof(connectionString));
            }

            var userInfo = databaseUri.UserInfo.Split(new[] { ':' }, 2);
            var username = Uri.UnescapeDataString(userInfo[0]);
            var password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty;
            var database = Uri.UnescapeDataString(databaseUri.AbsolutePath.Trim('/'));
            if (string.IsNullOrWhiteSpace(databaseUri.Host) ||
                string.IsNullOrWhiteSpace(username) ||
                string.IsNullOrWhiteSpace(database))
            {
                throw new ArgumentException("The PostgreSQL URL must include a host, username, and database.", nameof(connectionString));
            }

            var builder = new Npgsql.NpgsqlConnectionStringBuilder
            {
                Host = databaseUri.Host,
                Port = databaseUri.Port > 0 ? databaseUri.Port : 5432,
                Database = database,
                Username = username,
                Password = password
            };

            foreach (var parameter in databaseUri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = parameter.Split(new[] { '=' }, 2);
                var key = Uri.UnescapeDataString(parts[0].Replace('+', ' ')).ToLowerInvariant();
                var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : string.Empty;
                if (key == "sslmode")
                {
                    value = NormalizeSslMode(value);
                }

                var builderKey = key switch
                {
                    "sslmode" => "SSL Mode",
                    "channel_binding" => "Channel Binding",
                    "application_name" => "Application Name",
                    "connect_timeout" => "Timeout",
                    "sslrootcert" => "Root Certificate",
                    "sslcert" => "SSL Certificate",
                    "sslkey" => "SSL Key",
                    "options" => "Options",
                    "target_session_attrs" => "Target Session Attributes",
                    _ => throw new ArgumentException($"Unsupported PostgreSQL URL parameter '{key}'.", nameof(connectionString))
                };
                builder[builderKey] = value;
            }

            return builder.ConnectionString;
        }

        private static string NormalizeSslMode(string value)
        {
            return value.ToLowerInvariant() switch
            {
                "disable" => "Disable",
                "allow" => "Allow",
                "prefer" => "Prefer",
                "require" => "Require",
                "verify-ca" => "VerifyCA",
                "verify-full" => "VerifyFull",
                _ => throw new ArgumentException($"Unsupported PostgreSQL SSL mode '{value}'.", nameof(value))
            };
        }
    }
}
