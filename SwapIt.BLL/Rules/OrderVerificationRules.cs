using SwapIt.BLL.Common;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using System;
using System.Linq;
using System.Security.Cryptography;

namespace SwapIt.BLL.Rules
{
    public static class OrderVerificationRules
    {
        public static string GenerateCode() =>
            RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

        public static Result ValidateHandoverCode(Order order, Guid sellerId, string? verificationCode)
        {
            if (!order.OrderParties.Any(p => p.UserId == sellerId && p.Role == PartyRole.Seller))
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            if (!string.Equals(order.VerificationCode, verificationCode?.Trim(), StringComparison.Ordinal))
            {
                return Result.Fail(ErrorCode.ValidationError, "The verification code is incorrect.");
            }

            return Result.Ok();
        }
    }
}
