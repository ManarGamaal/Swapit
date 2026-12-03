using System;

namespace SwapIt.BLL.DTOs.Fee
{
    public class FeeSettingsDto
    {
        public int Id { get; set; } = 1;
        public decimal SwapFeePerParty { get; set; }
        public decimal SaleCommissionPercent { get; set; }
        public decimal ShippingFee { get; set; }
        public DateTime UpdatedAt { get; set; }
        public Guid? UpdatedByUserId { get; set; }
    }

    public class SaleFeeSnapshotDto
    {
        public decimal ItemPrice { get; set; }
        public decimal ShippingFee { get; set; }
        public decimal TotalAmount { get; set; }
    }

    public class SaleFeeDetailsDto
    {
        public decimal ItemPrice { get; set; }
        public decimal CommissionPercent { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal ShippingFee { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal SellerEarnings { get; set; }
    }

    public class SwapPartyFeeDto
    {
        public decimal PlatformFee { get; set; }
        public decimal ShippingFee { get; set; } = 0m;
        public decimal AmountToPay { get; set; }
        public decimal AmountToReceive { get; set; }
    }

    public class SwapFeeSnapshotDto
    {
        public decimal SwapFeePerParty { get; set; }
        public decimal ShippingFee { get; set; } = 0m;
        public decimal CashTopUp { get; set; }
        public SwapPartyFeeDto Proposer { get; set; } = new();
        public SwapPartyFeeDto Owner { get; set; } = new();
    }
}
