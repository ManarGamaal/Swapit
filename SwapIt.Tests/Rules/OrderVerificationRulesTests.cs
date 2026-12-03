using SwapIt.BLL.Common;
using SwapIt.BLL.Rules;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using System;
using System.Collections.Generic;
using Xunit;

namespace SwapIt.Tests.Rules
{
    public class OrderVerificationRulesTests
    {
        [Fact]
        public void GenerateCode_ReturnsSixDigits()
        {
            var code = OrderVerificationRules.GenerateCode();

            Assert.Matches("^[0-9]{6}$", code);
        }

        [Fact]
        public void ValidateHandoverCode_AcceptsCorrectCodeFromSeller()
        {
            var sellerId = Guid.NewGuid();
            var order = CreateOrder(sellerId, "123456");

            var result = OrderVerificationRules.ValidateHandoverCode(order, sellerId, "123456");

            Assert.True(result.IsSuccess);
        }

        [Fact]
        public void ValidateHandoverCode_RejectsWrongCode()
        {
            var sellerId = Guid.NewGuid();
            var order = CreateOrder(sellerId, "123456");

            var result = OrderVerificationRules.ValidateHandoverCode(order, sellerId, "654321");

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void ValidateHandoverCode_RejectsNonOwner()
        {
            var sellerId = Guid.NewGuid();
            var order = CreateOrder(sellerId, "123456");

            var result = OrderVerificationRules.ValidateHandoverCode(order, Guid.NewGuid(), "123456");

            Assert.False(result.IsSuccess);
            Assert.Equal(ErrorCode.NotFound, result.ErrorCode);
        }

        private static Order CreateOrder(Guid sellerId, string code) => new()
        {
            VerificationCode = code,
            OrderParties = new List<OrderParty>
            {
                new() { UserId = sellerId, Role = PartyRole.Seller }
            }
        };
    }
}
