using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SwapIt.BLL.Common.Options;
using SwapIt.BLL.Rules;
using SwapIt.BLL.Services.Implementations;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using System;

namespace SwapIt.BLL
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddBusinessServices(this IServiceCollection services, IConfiguration configuration)
        {
            // Register DAL dependencies
            services.AddDataAccess(configuration);

            // Upload Options
            services.Configure<UploadOptions>(options =>
            {
                var section = configuration.GetSection(UploadOptions.SectionName);
                var legacySection = configuration.GetSection("Uploads");
                options.Provider = section["Provider"] ?? "Local";
                options.RootPath = section["RootPath"] ?? legacySection["RootPath"] ?? string.Empty;
                options.RequestPath = section["RequestPath"] ?? legacySection["RequestPath"] ?? string.Empty;
                options.Bucket = section["Bucket"] ?? string.Empty;
                options.Region = section["Region"] ??
                    configuration["AWS_REGION"] ??
                    configuration["AWS_DEFAULT_REGION"] ??
                    "us-east-1";
                options.ServiceUrl = section["ServiceUrl"] ?? string.Empty;
                options.PublicBaseUrl = section["PublicBaseUrl"] ?? string.Empty;
                options.AccessKey = section["AccessKey"] ?? string.Empty;
                options.SecretKey = section["SecretKey"] ?? string.Empty;
                options.ForcePathStyle = bool.TryParse(section["ForcePathStyle"], out var forcePathStyle) &&
                                         forcePathStyle;
            });

            if (string.Equals(configuration["Storage:Provider"], "S3", StringComparison.OrdinalIgnoreCase))
            {
                var bucket = configuration["Storage:Bucket"];
                var region = configuration["Storage:Region"];
                var serviceUrl = configuration["Storage:ServiceUrl"];
                var accessKey = configuration["Storage:AccessKey"];
                var secretKey = configuration["Storage:SecretKey"];
                var forcePathStyle = bool.TryParse(configuration["Storage:ForcePathStyle"], out var configuredForcePathStyle) &&
                                     configuredForcePathStyle;
                if (string.IsNullOrWhiteSpace(bucket))
                {
                    throw new InvalidOperationException("Storage:Bucket must be configured when Storage:Provider is S3.");
                }

                services.AddSingleton<IAmazonS3>(_ =>
                {
                    var clientConfig = new AmazonS3Config
                    {
                        ForcePathStyle = forcePathStyle || !string.IsNullOrWhiteSpace(serviceUrl)
                    };
                    if (string.IsNullOrWhiteSpace(region))
                    {
                        region = configuration["AWS_REGION"] ?? configuration["AWS_DEFAULT_REGION"] ?? "us-east-1";
                    }

                    clientConfig.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
                    if (!string.IsNullOrWhiteSpace(serviceUrl))
                    {
                        clientConfig.ServiceURL = serviceUrl;
                    }

                    if (!string.IsNullOrWhiteSpace(accessKey) || !string.IsNullOrWhiteSpace(secretKey))
                    {
                        if (string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
                        {
                            throw new InvalidOperationException("Both Storage:AccessKey and Storage:SecretKey must be configured together.");
                        }

                        return new AmazonS3Client(
                            new BasicAWSCredentials(accessKey, secretKey),
                            clientConfig);
                    }

                    return new AmazonS3Client(clientConfig);
                });
            }

            // Built-in Time Provider
            services.AddSingleton(TimeProvider.System);

            // Rules
            services.AddSingleton<IFeeCalculator, FeeCalculator>();
            services.AddSingleton<IOrderStateMachine, OrderStateMachine>();

            // Business Services
            services.AddScoped<IFeeService, FeeService>();
            services.AddScoped<IFileStorageService, FileStorageService>();
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<IEmailService, DemoEmailService>();
            services.AddScoped<IPasswordChangeVerificationService, PasswordChangeVerificationService>();
            services.AddScoped<ICategoryService, CategoryService>();
            services.AddScoped<IAddressService, AddressService>();
            services.AddScoped<IUserProfileService, UserProfileService>();
            services.AddScoped<IListingService, ListingService>();
            services.AddScoped<IFavoriteService, FavoriteService>();
            services.AddScoped<IAuditService, AuditService>();
            services.AddScoped<IOrderLifecycleService, OrderLifecycleService>();
            services.AddScoped<ISaleOrderService, SaleOrderService>();
            services.AddScoped<ISwapService, SwapService>();
            services.AddScoped<ISwapOrderService, SwapOrderService>();
            services.AddScoped<IReviewService, ReviewService>();
            services.AddScoped<IReportService, ReportService>();

            // Admin Services (Phase 4)
            services.AddScoped<IAdminDashboardService, AdminDashboardService>();
            services.AddScoped<IAdminOrderService, AdminOrderService>();
            services.AddScoped<IAdminCategoryService, AdminCategoryService>();
            services.AddScoped<IAdminSettingsService, AdminSettingsService>();
            services.AddScoped<IAdminUserService, AdminUserService>();
            services.AddScoped<IAdminListingService, AdminListingService>();
            services.AddScoped<IAdminReportService, AdminReportService>();
            services.AddScoped<IAuditQueryService, AuditQueryService>();
            services.AddScoped<IRevenueReportService, RevenueReportService>();
            services.AddScoped<IExpiryService, ExpiryService>();

            return services;
        }

        // Backward-compatible overload
        public static IServiceCollection AddBusinessLogic(this IServiceCollection services, string connectionString)
        {
            services.AddDataAccess(connectionString);

            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<IFeeCalculator, FeeCalculator>();
            services.AddSingleton<IOrderStateMachine, OrderStateMachine>();

            services.AddScoped<IFeeService, FeeService>();
            services.AddScoped<IFileStorageService, FileStorageService>();
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<IEmailService, DemoEmailService>();
            services.AddScoped<IPasswordChangeVerificationService, PasswordChangeVerificationService>();
            services.AddScoped<ICategoryService, CategoryService>();
            services.AddScoped<IAddressService, AddressService>();
            services.AddScoped<IUserProfileService, UserProfileService>();
            services.AddScoped<IListingService, ListingService>();
            services.AddScoped<IFavoriteService, FavoriteService>();
            services.AddScoped<IAuditService, AuditService>();
            services.AddScoped<IOrderLifecycleService, OrderLifecycleService>();
            services.AddScoped<ISaleOrderService, SaleOrderService>();
            services.AddScoped<ISwapService, SwapService>();
            services.AddScoped<ISwapOrderService, SwapOrderService>();
            services.AddScoped<IReviewService, ReviewService>();
            services.AddScoped<IReportService, ReportService>();

            // Admin Services (Phase 4)
            services.AddScoped<IAdminDashboardService, AdminDashboardService>();
            services.AddScoped<IAdminOrderService, AdminOrderService>();
            services.AddScoped<IAdminCategoryService, AdminCategoryService>();
            services.AddScoped<IAdminSettingsService, AdminSettingsService>();
            services.AddScoped<IAdminUserService, AdminUserService>();
            services.AddScoped<IAdminListingService, AdminListingService>();
            services.AddScoped<IAdminReportService, AdminReportService>();
            services.AddScoped<IAuditQueryService, AuditQueryService>();
            services.AddScoped<IRevenueReportService, RevenueReportService>();
            services.AddScoped<IExpiryService, ExpiryService>();

            return services;
        }
    }
}
