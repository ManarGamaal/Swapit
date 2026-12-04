using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SwapIt.BLL;
using SwapIt.BLL.Common.Options;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL;
using SwapIt.DAL.Data;
using SwapIt.DAL.Models;
using SwapIt.PL.BackgroundServices;
using SwapIt.PL.Middleware;
using SwapIt.PL.Services;
using System;
using System.IO;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);

const long ListingUploadRequestLimitBytes = 35L * 1024 * 1024;
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = ListingUploadRequestLimitBytes;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = ListingUploadRequestLimitBytes;
});

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// 1. Data Access and Business Logic Services
builder.Services.AddDataAccess(builder.Configuration);
builder.Services.AddBusinessServices(builder.Configuration);

// 2. PL Identity Bridge
builder.Services.AddScoped<IIdentityBridge, IdentityBridge>();

// Favorite hearts: one lookup per request tells every listing card whether it is saved by the current user
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IFavoriteStateProvider, FavoriteStateProvider>();

// Startup validation: Ensure IIdentityBridge is registered
if (builder.Services.All(s => s.ServiceType != typeof(IIdentityBridge)))
{
    throw new InvalidOperationException("IIdentityBridge is required but has not been registered in the service collection.");
}

// 3. Upload Options Configuration
builder.Services.Configure<UploadOptions>(options =>
{
    var configuredRootPath = builder.Configuration["Storage:RootPath"] ?? builder.Configuration["Uploads:RootPath"];
    options.RootPath = !string.IsNullOrWhiteSpace(configuredRootPath)
        ? configuredRootPath
        : builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
    // Files are stored in wwwroot/uploads/<folder>/ and the storage service already adds "/uploads/" to the URL.
    // A non-empty prefix here produced broken links like /uploads/uploads/listings/xxx.jpg.
    options.RequestPath = builder.Configuration["Storage:RequestPath"] ??
                          builder.Configuration["Uploads:RequestPath"] ??
                          string.Empty;
});

// 4. ASP.NET Core Identity with ApplicationUser, Guid keys, and Roles
builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
{
    // Password policy: min 8, uppercase, lowercase, digit
    options.Password.RequiredLength = 8;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireDigit = true;
    options.Password.RequireNonAlphanumeric = false;

    // Lockout policy: 5 failed attempts, 10 minutes lockout, enabled for new users
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;

    // User settings: unique email required
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders();

// 5. Authentication Cookie Settings & Security Stamp Interval
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(24);
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.LogoutPath = "/Account/Logout";

    // Immediate rejection of blocked users during cookie principal validation (BR-16)
    options.Events.OnValidatePrincipal = async context =>
    {
        if (context.Principal == null)
        {
            return;
        }

        var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.GetUserAsync(context.Principal);
        if (user == null || user.IsBlocked)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
    };
});

builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.FromMinutes(1);
});

// 6. Global Antiforgery Filter on all POST/PUT/DELETE
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

// 7. Hosted Background Service for Order & Proposal Expiry
if (builder.Configuration.GetValue<bool>("Background:Enabled", true))
{
    builder.Services.AddHostedService<ExpiryBackgroundService>();
}

var app = builder.Build();

app.UseForwardedHeaders();

if (args.Contains("--validate-routes-only"))
{
    SwapIt.PL.Validation.ViewRouteValidator.ValidateViewLinks(app.Environment.ContentRootPath, app.Logger);
    return;
}

// 7. Physical Upload Directories Initialization
var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (!string.Equals(builder.Configuration["Storage:Provider"], "S3", StringComparison.OrdinalIgnoreCase))
{
    Directory.CreateDirectory(Path.Combine(webRoot, "uploads", "listings"));
    Directory.CreateDirectory(Path.Combine(webRoot, "uploads", "avatars"));
}

// 8. Security Headers
app.UseMiddleware<SecurityHeadersMiddleware>();

// 9. Error Handling Pipeline & Development Route Validation
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
    SwapIt.PL.Validation.ViewRouteValidator.ValidateViewLinks(app.Environment.ContentRootPath, app.Logger);
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Home/StatusCodeHandler", "?code={0}");
app.UseHttpsRedirection();
app.UseStaticFiles();

// Backward compatibility: photos saved earlier were stored with the duplicated "/uploads/uploads/..." URL.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.Combine(webRoot, "uploads")),
    RequestPath = "/uploads/uploads"
});

app.UseRouting();

// 10. Authentication & Authorization Pipeline
app.UseAuthentication();
app.UseMiddleware<BlockedUserMiddleware>();
app.UseAuthorization();

// 11. Endpoint Routing
app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));

// 12. Database Migration & Seeding
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var dbContext = services.GetRequiredService<AppDbContext>();
    if (builder.Configuration.GetValue<bool>("Database:AutoMigrate"))
    {
        await dbContext.Database.MigrateAsync();
    }

    var seeder = services.GetRequiredService<DbSeeder>();
    await seeder.EnsureEssentialSeedAsync();
    await seeder.SeedDemoDataIfRequestedAsync();
}

if (args.Contains("--seed-only"))
{
    return;
}

app.Run();
