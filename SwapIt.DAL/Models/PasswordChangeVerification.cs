using System;

namespace SwapIt.DAL.Models
{
    public class PasswordChangeVerification
    {
        public Guid Id { get; set; }
        public Guid UserId { get; set; }
        public byte[] CodeHash { get; set; } = Array.Empty<byte>();
        public byte[] CodeSalt { get; set; } = Array.Empty<byte>();
        public DateTime CreatedAt { get; set; }
        public DateTime LastSentAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public int Attempts { get; set; }
        public bool IsInvalidated { get; set; }
    }
}
