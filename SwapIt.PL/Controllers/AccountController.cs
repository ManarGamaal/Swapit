using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SwapIt.BLL.DTOs.Admin;
using SwapIt.BLL.DTOs.User;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using SwapIt.DAL.Repositories.Interfaces;
using SwapIt.PL.Extensions;
using SwapIt.PL.ViewModels;
using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.PL.Controllers
{
    public class AccountController : BaseController
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly IUserProfileService _userProfileService;
        private readonly IPasswordChangeVerificationService _passwordChangeVerificationService;
        private readonly IAuditService _auditService;
        private readonly INotificationService _notificationService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IConfiguration _configuration;
        private readonly IHostEnvironment _environment;
        private readonly ILogger<AccountController> _logger;
        private const string PendingPasswordChangeKey = "PendingPasswordChange";
        private const string DemoVerificationCodeKey = "PasswordChangeDemoCode";

        public AccountController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            IUserProfileService userProfileService,
            IPasswordChangeVerificationService passwordChangeVerificationService,
            IAuditService auditService,
            INotificationService notificationService,
            IUnitOfWork unitOfWork,
            IConfiguration configuration,
            IHostEnvironment environment,
            ILogger<AccountController> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _userProfileService = userProfileService;
            _passwordChangeVerificationService = passwordChangeVerificationService;
            _auditService = auditService;
            _notificationService = notificationService;
            _unitOfWork = unitOfWork;
            _configuration = configuration;
            _environment = environment;
            _logger = logger;
        }

        [HttpGet]
        public IActionResult Register()
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Home");
            }

            return View(new RegisterViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var existingUser = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (existingUser != null)
            {
                ModelState.AddModelError("Email", "An account with this email address already exists.");
                return View(model);
            }

            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = model.Email.Trim(),
                Email = model.Email.Trim(),
                FullName = model.FullName.Trim(),
                PhoneNumber = model.PhoneNumber.Trim(),
                CreatedAt = DateTime.UtcNow
            };

            var createResult = await _userManager.CreateAsync(user, model.Password);
            if (!createResult.Succeeded)
            {
                foreach (var err in createResult.Errors)
                {
                    if (!string.IsNullOrWhiteSpace(err.Description))
                    {
                        ModelState.AddModelError(string.Empty, err.Description);
                    }
                }
                return View(model);
            }

            // Always assign role User (never Admin)
            var roleResult = await _userManager.AddToRoleAsync(user, "User");
            if (!roleResult.Succeeded)
            {
                _logger.LogError("Failed to assign role 'User' to newly registered user {UserId}", user.Id);
            }

            _logger.LogInformation("New user registered successfully: {UserId} ({Email})", user.Id, user.Email);

            await _signInManager.SignInAsync(user, isPersistent: false);
            TempData["Success"] = "Welcome to SwapIt! Your account has been created successfully.";
            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public IActionResult Login(string? returnUrl = null, bool? blocked = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Home");
            }

            if (blocked == true)
            {
                ViewBag.IsBlocked = true;
            }

            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                _logger.LogWarning("Failed login attempt for non-existent email: {Email}", model.Email);
                ModelState.AddModelError(string.Empty, "Invalid email or password.");
                return View(model);
            }

            if (await _userManager.IsLockedOutAsync(user))
            {
                ViewBag.IsLockedOut = true;
                _logger.LogWarning("Login attempt for locked-out user {UserId} ({Email})", user.Id, user.Email);
                return View(model);
            }

            if (user.IsBlocked)
            {
                ViewBag.IsBlocked = true;
                _logger.LogWarning("Blocked user attempted login: {UserId} ({Email})", user.Id, user.Email);
                return View(model);
            }

            var result = await _signInManager.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);

            if (result.IsLockedOut)
            {
                ViewBag.IsLockedOut = true;
                _logger.LogWarning("User account locked out after failed attempt: {UserId} ({Email})", user.Id, user.Email);
                return View(model);
            }

            if (result.Succeeded)
            {
                if (user.IsBlocked)
                {
                    await _signInManager.SignOutAsync();
                    ViewBag.IsBlocked = true;
                    return View(model);
                }

                _logger.LogInformation("User logged in: {UserId} ({Email})", user.Id, user.Email);

                // Admin accounts redirected to Admin area
                if (await _userManager.IsInRoleAsync(user, "Admin"))
                {
                    return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
                }

                return SafeLocalRedirect(model.ReturnUrl);
            }

            _logger.LogWarning("Invalid password entered for user: {Email}", model.Email);
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            TempData["Success"] = "You have been logged out successfully.";
            return RedirectToAction("Index", "Home");
        }

        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Profile(CancellationToken ct)
        {
            var res = await _userProfileService.GetMyProfileAsync(CurrentUserId, ct);
            if (!res.IsSuccess || res.Data == null)
            {
                return NotFound();
            }

            var model = new ProfileViewModel
            {
                FullName = res.Data.FullName,
                Email = res.Data.Email,
                PhoneNumber = res.Data.PhoneNumber,
                AvatarPath = res.Data.AvatarPath,
                Governorate = res.Data.Governorate
            };

            return View(model);
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(5 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 5 * 1024 * 1024)]
        public async Task<IActionResult> Profile(ProfileViewModel model, CancellationToken ct)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var updateDto = new UpdateProfileDto
            {
                FullName = model.FullName,
                PhoneNumber = model.PhoneNumber,
                AvatarFile = model.AvatarFile?.ToDto()
            };

            var updateRes = await _userProfileService.UpdateProfileAsync(CurrentUserId, updateDto, ct);
            if (!updateRes.IsSuccess)
            {
                AddErrors(updateRes);
                return View(model);
            }

            TempData["Success"] = "Profile updated successfully.";
            return RedirectToAction("Profile");
        }

        [Authorize]
        [HttpGet]
        public IActionResult ChangePassword()
        {
            return View(new ChangePasswordViewModel());
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            if (string.IsNullOrEmpty(model.CurrentPassword) ||
                !await _userManager.CheckPasswordAsync(user, model.CurrentPassword))
            {
                ModelState.AddModelError(nameof(model.CurrentPassword), "The current password is incorrect.");
                return View(model);
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            foreach (var validator in _userManager.PasswordValidators)
            {
                var validationResult = await validator.ValidateAsync(_userManager, user, model.NewPassword);
                foreach (var error in validationResult.Errors)
                {
                    if (!string.IsNullOrWhiteSpace(error.Description))
                    {
                        ModelState.AddModelError(nameof(model.NewPassword), error.Description);
                    }
                }
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var passwordResetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var sendResult = await _passwordChangeVerificationService.SendCodeAsync(
                user.Id,
                user.Email ?? string.Empty,
                HttpContext.RequestAborted);
            if (sendResult.Status == PasswordChangeVerificationStatus.RateLimited)
            {
                ModelState.AddModelError(string.Empty, $"Please wait {sendResult.ResendWaitSeconds} seconds before requesting another code.");
                return View(model);
            }

            TempData[PendingPasswordChangeKey] = JsonSerializer.Serialize(
                new PendingPasswordChange(
                    user.Id,
                    model.NewPassword,
                    passwordResetToken));
            StoreDemoCode(sendResult.Code);
            return RedirectToAction(nameof(VerifyPasswordChange));
        }

        [Authorize]
        [HttpGet]
        public async Task<IActionResult> VerifyPasswordChange(CancellationToken ct)
        {
            var pending = GetPendingPasswordChange();
            if (pending == null || pending.UserId != CurrentUserId)
            {
                TempData.Remove(PendingPasswordChangeKey);
                return RedirectToAction(nameof(ChangePassword));
            }

            var resendWait = await _passwordChangeVerificationService.GetResendWaitSecondsAsync(pending.UserId, ct);
            if (resendWait == null)
            {
                TempData.Remove(PendingPasswordChangeKey);
                return RedirectToAction(nameof(ChangePassword));
            }

            return View(CreateVerificationViewModel(TempData.Peek(DemoVerificationCodeKey) as string, resendWait.Value));
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> VerifyPasswordChange(VerifyPasswordChangeViewModel model, CancellationToken ct)
        {
            var pending = GetPendingPasswordChange();
            if (pending == null || pending.UserId != CurrentUserId)
            {
                TempData.Remove(PendingPasswordChangeKey);
                return RedirectToAction(nameof(ChangePassword));
            }

            if (!ModelState.IsValid)
            {
                return await ReturnVerificationViewAsync(model, pending.UserId, ct);
            }

            var verificationResult = await _passwordChangeVerificationService.VerifyCodeAsync(
                pending.UserId,
                model.Code,
                ct);
            if (verificationResult.Status != PasswordChangeVerificationStatus.Verified)
            {
                var message = verificationResult.Status switch
                {
                    PasswordChangeVerificationStatus.Expired => "This code has expired. Request a new code to continue.",
                    PasswordChangeVerificationStatus.MaxAttemptsReached => "Too many incorrect attempts. Request a new code to continue.",
                    PasswordChangeVerificationStatus.NotFound => "Your verification request is no longer available. Start again.",
                    _ => "The verification code is incorrect."
                };
                ModelState.AddModelError(nameof(model.Code), message);
                if (verificationResult.Status == PasswordChangeVerificationStatus.NotFound)
                {
                    TempData.Remove(PendingPasswordChangeKey);
                    return RedirectToAction(nameof(ChangePassword));
                }

                return await ReturnVerificationViewAsync(model, pending.UserId, ct);
            }

            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            var result = await _userManager.ResetPasswordAsync(user, pending.PasswordResetToken, pending.NewPassword);
            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    if (!string.IsNullOrWhiteSpace(error.Description))
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }
                return await ReturnVerificationViewAsync(model, pending.UserId, ct);
            }

            await _userManager.UpdateSecurityStampAsync(user);
            await _signInManager.RefreshSignInAsync(user);
            await _passwordChangeVerificationService.CompleteAsync(user.Id, ct);

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "ChangePassword",
                EntityType = "ApplicationUser",
                EntityId = user.Id.ToString(),
                NewValue = "Password changed",
                Reason = "Verified password-change code",
                AdminUserId = user.Id
            }, ct);
            _notificationService.Create(
                user.Id,
                NotificationType.SecurityAlert,
                "Password changed",
                "Your account password was changed successfully.",
                "/Account/Profile");
            await _unitOfWork.SaveChangesAsync(ct);

            TempData.Remove(PendingPasswordChangeKey);
            TempData.Remove(DemoVerificationCodeKey);

            TempData["Success"] = "Your password has been changed successfully.";
            return RedirectToAction("Profile");
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendPasswordChangeCode(CancellationToken ct)
        {
            var pending = GetPendingPasswordChange();
            if (pending == null || pending.UserId != CurrentUserId)
            {
                TempData.Remove(PendingPasswordChangeKey);
                return RedirectToAction(nameof(ChangePassword));
            }

            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            var result = await _passwordChangeVerificationService.SendCodeAsync(
                user.Id,
                user.Email ?? string.Empty,
                ct);
            if (result.Status == PasswordChangeVerificationStatus.RateLimited)
            {
                TempData["Error"] = $"Please wait {result.ResendWaitSeconds} seconds before requesting another code.";
            }
            else
            {
                var passwordResetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
                TempData[PendingPasswordChangeKey] = JsonSerializer.Serialize(
                    pending with { PasswordResetToken = passwordResetToken });
                StoreDemoCode(result.Code);
                TempData["Success"] = "A new verification code has been sent.";
            }

            return RedirectToAction(nameof(VerifyPasswordChange));
        }

        private VerifyPasswordChangeViewModel CreateVerificationViewModel(string? demoCode, int resendWaitSeconds)
        {
            var demoMode = _configuration.GetValue<bool>("Email:DemoMode");
            return new VerifyPasswordChangeViewModel
            {
                DemoMode = demoMode,
                DemoCode = demoMode ? demoCode : null,
                ResendWaitSeconds = resendWaitSeconds
            };
        }

        private async Task<IActionResult> ReturnVerificationViewAsync(
            VerifyPasswordChangeViewModel submittedModel,
            Guid userId,
            CancellationToken ct)
        {
            var resendWait = await _passwordChangeVerificationService.GetResendWaitSecondsAsync(userId, ct);
            if (resendWait == null)
            {
                TempData.Remove(PendingPasswordChangeKey);
                return RedirectToAction(nameof(ChangePassword));
            }

            var model = CreateVerificationViewModel(
                TempData.Peek(DemoVerificationCodeKey) as string,
                resendWait.Value);
            model.Code = submittedModel.Code;
            return View(nameof(VerifyPasswordChange), model);
        }

        private void StoreDemoCode(string? code)
        {
            if (_configuration.GetValue<bool>("Email:DemoMode"))
            {
                TempData[DemoVerificationCodeKey] = code;
            }
            else
            {
                TempData.Remove(DemoVerificationCodeKey);
            }
        }

        private PendingPasswordChange? GetPendingPasswordChange()
        {
            var serialized = TempData.Peek(PendingPasswordChangeKey) as string;
            return string.IsNullOrEmpty(serialized)
                ? null
                : JsonSerializer.Deserialize<PendingPasswordChange>(serialized);
        }

        private sealed record PendingPasswordChange(Guid UserId, string NewPassword, string PasswordResetToken);

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View(new ForgotPasswordViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user != null)
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var resetLink = Url.Action("ResetPassword", "Account", new { token, email = user.Email }, Request.Scheme);

                if (_environment.IsDevelopment())
                {
                    _logger.LogInformation("Password reset link generated for {Email}: {ResetLink}", user.Email, resetLink);
                }
            }

            // Uniform message to prevent account enumeration
            TempData["Success"] = "If your email address is registered, password reset instructions have been sent.";
            return View(model);
        }

        [HttpGet]
        public IActionResult ResetPassword(string? token = null, string? email = null)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(email))
            {
                return BadRequest("A valid password reset token and email are required.");
            }

            return View(new ResetPasswordViewModel
            {
                Token = token,
                Email = email
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email.Trim());
            if (user == null)
            {
                // To prevent enumeration, redirect with success message
                TempData["Success"] = "Password has been reset successfully. You can now log in.";
                return RedirectToAction("Login");
            }

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.NewPassword);
            if (!result.Succeeded)
            {
                foreach (var err in result.Errors)
                {
                    if (!string.IsNullOrWhiteSpace(err.Description))
                    {
                        ModelState.AddModelError(string.Empty, err.Description);
                    }
                }
                return View(model);
            }

            await _userManager.UpdateSecurityStampAsync(user);
            TempData["Success"] = "Password has been reset successfully. You can now log in.";
            return RedirectToAction("Login");
        }

        [HttpGet]
        public IActionResult AccessDenied(string? returnUrl = null)
        {
            ViewBag.ReturnUrl = returnUrl;
            return View("~/Views/Shared/AccessDenied.cshtml");
        }
    }
}
