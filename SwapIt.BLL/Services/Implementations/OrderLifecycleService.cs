using Microsoft.EntityFrameworkCore;
using SwapIt.BLL.Common;
using SwapIt.BLL.DTOs.Admin;
using SwapIt.BLL.Rules;
using SwapIt.BLL.Services.Interfaces;
using SwapIt.DAL.Models;
using SwapIt.DAL.Models.Enums;
using SwapIt.DAL.Repositories.Interfaces;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SwapIt.BLL.Services.Implementations
{
    public class OrderLifecycleService : IOrderLifecycleService
    {
        private readonly IUnitOfWork _uow;
        private readonly IOrderStateMachine _stateMachine;
        private readonly INotificationService _notificationService;
        private readonly IAuditService _auditService;
        private readonly TimeProvider _timeProvider;

        public OrderLifecycleService(
            IUnitOfWork uow,
            IOrderStateMachine stateMachine,
            INotificationService notificationService,
            IAuditService auditService,
            TimeProvider timeProvider)
        {
            _uow = uow;
            _stateMachine = stateMachine;
            _notificationService = notificationService;
            _auditService = auditService;
            _timeProvider = timeProvider;
        }

        public async Task<Result> VerifyHandoverCodeAsync(
            Guid orderId,
            Guid sellerId,
            string verificationCode,
            CancellationToken ct = default)
        {
            return await ConfirmBuyerReceiptCoreAsync(
                orderId,
                sellerId,
                PartyRole.Seller,
                verificationCode,
                requireCode: true,
                ct);
        }

        public async Task<Result> ConfirmSellerPaymentReceivedAsync(
            Guid orderId,
            Guid sellerId,
            CancellationToken ct = default)
        {
            var order = await LoadOrderForMutationAsync(orderId, ct);
            if (order == null || order.Type != OrderType.Sale ||
                !order.OrderParties.Any(p => p.UserId == sellerId && p.Role == PartyRole.Seller))
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            if (order.SellerPaymentConfirmedAt.HasValue)
            {
                return Result.Ok();
            }

            if (order.Status != OrderStatus.Confirmed &&
                order.Status != OrderStatus.Shipped &&
                order.Status != OrderStatus.Delivered)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "Payment can only be confirmed for a confirmed or shipped sale.");
            }

            var oldStatus = order.Status;
            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            order.SellerPaymentConfirmedAt = nowUtc;
            order.PaymentStatus = PaymentStatus.Paid;

            var completed = TryCompleteSale(order, nowUtc);
            var note = completed
                ? "Seller confirmed payment received; both confirmations are complete."
                : "Seller confirmed payment received.";
            AddHistory(order, oldStatus, order.Status, sellerId, nowUtc, note);
            NotifyOtherPartyOfSaleAction(
                order,
                sellerId,
                completed ? NotificationType.OrderCompleted : NotificationType.OrderStatusChanged,
                $"Payment confirmed for order #{order.OrderNumber}",
                completed
                    ? $"The seller confirmed payment for order #{order.OrderNumber}; both confirmations are complete."
                    : $"The seller confirmed receiving payment for order #{order.OrderNumber}.");

            return await SaveOrderChangesAsync(ct);
        }

        public async Task<Result> MarkSaleShippedAsync(
            Guid orderId,
            Guid sellerId,
            CancellationToken ct = default)
        {
            var order = await LoadOrderForMutationAsync(orderId, ct);
            if (order == null || order.Type != OrderType.Sale ||
                !order.OrderParties.Any(p => p.UserId == sellerId && p.Role == PartyRole.Seller))
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            if (order.ShippedAt.HasValue)
            {
                return Result.Ok();
            }

            if (order.Status != OrderStatus.Confirmed)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "Only a confirmed sale can be marked as shipped.");
            }

            var validation = _stateMachine.ValidateTransition(
                OrderType.Sale,
                order.Status,
                OrderStatus.Shipped,
                "Seller",
                hasReason: false,
                hasCourierInfo: false);
            if (!validation.IsSuccess)
            {
                return validation;
            }

            var oldStatus = order.Status;
            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            order.Status = OrderStatus.Shipped;
            order.ShippedAt = nowUtc;
            foreach (var item in order.OrderItems)
            {
                item.ShippedAt = nowUtc;
            }

            AddHistory(order, oldStatus, order.Status, sellerId, nowUtc, "Seller marked the item as shipped / handed over.");
            NotifyOtherPartyOfSaleAction(
                order,
                sellerId,
                NotificationType.OrderShipped,
                $"Order #{order.OrderNumber} shipped",
                $"The seller marked order #{order.OrderNumber} as shipped / handed over.");

            return await SaveOrderChangesAsync(ct);
        }

        public Task<Result> ConfirmBuyerReceiptAsync(
            Guid orderId,
            Guid buyerId,
            string? verificationCode = null,
            CancellationToken ct = default)
        {
            return ConfirmBuyerReceiptCoreAsync(
                orderId,
                buyerId,
                PartyRole.Buyer,
                verificationCode,
                requireCode: false,
                ct);
        }

        private async Task<Result> ConfirmBuyerReceiptCoreAsync(
            Guid orderId,
            Guid actorUserId,
            PartyRole actorPartyRole,
            string? verificationCode,
            bool requireCode,
            CancellationToken ct)
        {
            var order = await LoadOrderForMutationAsync(orderId, ct);
            if (order == null || order.Type != OrderType.Sale ||
                !order.OrderParties.Any(p => p.UserId == actorUserId && p.Role == actorPartyRole))
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            if (order.BuyerReceiptConfirmedAt.HasValue)
            {
                return Result.Ok();
            }

            if (order.Status != OrderStatus.Shipped && order.Status != OrderStatus.Delivered)
            {
                return Result.Fail(ErrorCode.InvalidOperation, "Receipt can only be confirmed after the item has shipped.");
            }

            if (requireCode && string.IsNullOrWhiteSpace(verificationCode))
            {
                return Result.Fail(ErrorCode.ValidationError, "The buyer's verification code is required.");
            }

            if (!string.IsNullOrWhiteSpace(verificationCode) &&
                !string.Equals(order.VerificationCode, verificationCode.Trim(), StringComparison.Ordinal))
            {
                return Result.Fail(ErrorCode.ValidationError, "The verification code is incorrect.");
            }

            var oldStatus = order.Status;
            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
            order.BuyerReceiptConfirmedAt = nowUtc;
            var completed = TryCompleteSale(order, nowUtc);
            var note = completed
                ? "Buyer confirmed item receipt; both confirmations are complete."
                : "Buyer confirmed item receipt.";
            AddHistory(order, oldStatus, order.Status, actorUserId, nowUtc, note);
            NotifyOtherPartyOfSaleAction(
                order,
                actorUserId,
                completed ? NotificationType.OrderCompleted : NotificationType.OrderStatusChanged,
                completed
                    ? $"Order #{order.OrderNumber} completed"
                    : $"Receipt confirmed for order #{order.OrderNumber}",
                completed
                    ? $"The buyer confirmed receipt for order #{order.OrderNumber}; both confirmations are complete."
                    : $"The buyer confirmed receipt of order #{order.OrderNumber}.");

            return await SaveOrderChangesAsync(ct);
        }

        public async Task<Result> TransitionStatusAsync(
            Guid orderId,
            OrderStatus targetStatus,
            Guid actorUserId,
            string actorRole,
            string? note = null,
            string? cancelReason = null,
            string? courierName = null,
            string? trackingNumber = null,
            CancellationToken ct = default)
        {
            var order = await _uow.Orders.Query(track: true)
                .Include(o => o.OrderParties)
                    .ThenInclude(p => p.User)
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Listing)
                .Include(o => o.OrderStatusHistories)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            var isAdmin = actorRole.Equals("Admin", StringComparison.OrdinalIgnoreCase);
            var isSystem = actorRole.Equals("System", StringComparison.OrdinalIgnoreCase);

            // IDOR Protection: Non-admins and non-system calls must be a party to the order
            if (!isAdmin && !isSystem)
            {
                var isParty = IsActorParty(order, actorUserId, actorRole);
                if (!isParty)
                {
                    return Result.Fail(ErrorCode.NotFound, "Order not found.");
                }
            }

            if (order.Status == targetStatus)
            {
                return Result.Ok();
            }

            if (order.Type == OrderType.Sale &&
                targetStatus == OrderStatus.Completed &&
                (!order.SellerPaymentConfirmedAt.HasValue || !order.BuyerReceiptConfirmedAt.HasValue))
            {
                return Result.Fail(ErrorCode.InvalidOperation, "A sale can only be completed after both parties confirm.");
            }

            var hasEffectiveCourierInfo = !string.IsNullOrWhiteSpace(courierName ?? order.CourierName) &&
                                          !string.IsNullOrWhiteSpace(trackingNumber ?? order.TrackingNumber);

            var validation = _stateMachine.ValidateTransition(
                order.Type,
                order.Status,
                targetStatus,
                actorRole,
                !string.IsNullOrWhiteSpace(cancelReason ?? note),
                hasEffectiveCourierInfo);

            if (!validation.IsSuccess)
            {
                return validation;
            }

            var oldStatus = order.Status;
            order.Status = targetStatus;

            if (!string.IsNullOrWhiteSpace(courierName))
            {
                order.CourierName = courierName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(trackingNumber))
            {
                order.TrackingNumber = trackingNumber.Trim();
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

            // Fulfillment / Milestone timestamps & side effects
            if (targetStatus == OrderStatus.Shipped)
            {
                order.ShippedAt = nowUtc;
                foreach (var item in order.OrderItems)
                {
                    item.ShippedAt = nowUtc;
                    item.CourierName = order.CourierName;
                    item.TrackingNumber = order.TrackingNumber;
                }
            }
            else if (targetStatus == OrderStatus.Delivered)
            {
                order.DeliveredAt = nowUtc;
                foreach (var item in order.OrderItems)
                {
                    item.DeliveredAt = nowUtc;
                }
            }
            else if (targetStatus == OrderStatus.Completed)
            {
                order.CompletedAt = nowUtc;

                // Mark payment as paid if cash on delivery
                if (order.PaymentStatus == PaymentStatus.Unpaid)
                {
                    order.PaymentStatus = PaymentStatus.Paid;
                }

                // Update listings to Sold / Swapped
                foreach (var item in order.OrderItems)
                {
                    if (item.Listing != null)
                    {
                        item.Listing.Status = order.Type == OrderType.Sale
                            ? ListingStatus.Sold
                            : ListingStatus.Swapped;
                    }
                }
            }
            else if (targetStatus == OrderStatus.Cancelled)
            {
                order.CancelReason = cancelReason ?? note;
                order.CancelledByUserId = actorUserId;

                // Refund payment if was paid
                if (order.PaymentStatus == PaymentStatus.Paid)
                {
                    order.PaymentStatus = PaymentStatus.Refunded;
                }

                // Release reserved listings back to Active
                foreach (var item in order.OrderItems)
                {
                    if (item.Listing != null && !item.Listing.IsDeleted && item.Listing.Status == ListingStatus.Reserved)
                    {
                        item.Listing.Status = ListingStatus.Active;
                    }
                }
            }

            // Determine effective user for status history (satisfying foreign key constraint to AspNetUsers)
            var effectiveUserId = (isSystem && actorUserId == Guid.Empty)
                ? (order.OrderParties.FirstOrDefault()?.UserId ?? Guid.Empty)
                : actorUserId;

            // Record status history entry
            var history = new OrderStatusHistory
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                FromStatus = oldStatus,
                ToStatus = targetStatus,
                Note = isSystem ? $"[System Auto-Cancelled] {cancelReason ?? note}" : (cancelReason ?? note),
                ChangedByUserId = effectiveUserId,
                ChangedAt = nowUtc
            };
            _uow.Repository<OrderStatusHistory>().Add(history);

            // Audit log for Admin or System actions
            if (isAdmin || isSystem)
            {
                await _auditService.LogActionAsync(new CreateAuditLogDto
                {
                    Action = isSystem ? $"System_Order_{targetStatus}" : $"Order_{targetStatus}",
                    EntityType = "Order",
                    EntityId = order.Id.ToString(),
                    OldValue = oldStatus.ToString(),
                    NewValue = targetStatus.ToString(),
                    Reason = cancelReason ?? note,
                    AdminUserId = effectiveUserId
                }, ct);
            }

            // Notifications
            NotifyPartiesOnStatusChange(order, targetStatus, actorUserId);

            // Save with ambient transaction support and concurrency catch
            return await SaveOrderChangesAsync(ct);
        }

        public async Task<Result> UpdatePaymentStatusAsync(
            Guid orderId,
            PaymentStatus newPaymentStatus,
            Guid adminUserId,
            string? note = null,
            CancellationToken ct = default)
        {
            var order = await _uow.Orders.Query(track: true)
                .Include(o => o.OrderStatusHistories)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            var oldPaymentStatus = order.PaymentStatus;
            if (oldPaymentStatus == newPaymentStatus)
            {
                return Result.Ok();
            }

            order.PaymentStatus = newPaymentStatus;

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

            var history = new OrderStatusHistory
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                FromStatus = order.Status,
                ToStatus = order.Status,
                Note = $"Payment status updated from {oldPaymentStatus} to {newPaymentStatus}. {note}".Trim(),
                ChangedByUserId = adminUserId,
                ChangedAt = nowUtc
            };
            _uow.Repository<OrderStatusHistory>().Add(history);

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "UpdatePaymentStatus",
                EntityType = "Order",
                EntityId = order.Id.ToString(),
                OldValue = oldPaymentStatus.ToString(),
                NewValue = newPaymentStatus.ToString(),
                Reason = note,
                AdminUserId = adminUserId
            }, ct);

            return await SaveOrderChangesAsync(ct);
        }

        public async Task<Result> UpdateCourierInfoAsync(
            Guid orderId,
            string courierName,
            string trackingNumber,
            Guid adminUserId,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(courierName))
            {
                return Result.Fail(ErrorCode.ValidationError, "Courier name is required.");
            }

            if (string.IsNullOrWhiteSpace(trackingNumber))
            {
                return Result.Fail(ErrorCode.ValidationError, "Tracking number is required.");
            }

            var order = await _uow.Orders.Query(track: true)
                .Include(o => o.OrderItems)
                .Include(o => o.OrderStatusHistories)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            var oldCourier = order.CourierName;
            var oldTracking = order.TrackingNumber;

            order.CourierName = courierName.Trim();
            order.TrackingNumber = trackingNumber.Trim();

            foreach (var item in order.OrderItems)
            {
                item.CourierName = order.CourierName;
                item.TrackingNumber = order.TrackingNumber;
            }

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

            var history = new OrderStatusHistory
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                FromStatus = order.Status,
                ToStatus = order.Status,
                Note = $"Logistics assigned: Courier '{courierName.Trim()}', Tracking #{trackingNumber.Trim()}",
                ChangedByUserId = adminUserId,
                ChangedAt = nowUtc
            };
            _uow.Repository<OrderStatusHistory>().Add(history);

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "UpdateCourierInfo",
                EntityType = "Order",
                EntityId = order.Id.ToString(),
                OldValue = $"{oldCourier} / {oldTracking}",
                NewValue = $"{order.CourierName} / {order.TrackingNumber}",
                Reason = "Assigned logistics details",
                AdminUserId = adminUserId
            }, ct);

            return await SaveOrderChangesAsync(ct);
        }

        public async Task<Result> AddInternalNoteAsync(
            Guid orderId,
            string note,
            Guid adminUserId,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(note))
            {
                return Result.Fail(ErrorCode.ValidationError, "Note content cannot be empty.");
            }

            var order = await _uow.Orders.Query(track: true)
                .Include(o => o.OrderStatusHistories)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);

            if (order == null)
            {
                return Result.Fail(ErrorCode.NotFound, "Order not found.");
            }

            order.InternalNote = note.Trim();

            var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

            var history = new OrderStatusHistory
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                FromStatus = order.Status,
                ToStatus = order.Status,
                Note = $"[Admin Note] {note.Trim()}",
                ChangedByUserId = adminUserId,
                ChangedAt = nowUtc
            };
            _uow.Repository<OrderStatusHistory>().Add(history);

            await _auditService.LogActionAsync(new CreateAuditLogDto
            {
                Action = "AddInternalNote",
                EntityType = "Order",
                EntityId = order.Id.ToString(),
                NewValue = note.Trim(),
                Reason = "Internal admin note",
                AdminUserId = adminUserId
            }, ct);

            return await SaveOrderChangesAsync(ct);
        }

        private async Task<Order?> LoadOrderForMutationAsync(Guid orderId, CancellationToken ct)
        {
            return await _uow.Orders.Query(track: true)
                .Include(o => o.OrderParties)
                .Include(o => o.OrderItems)
                    .ThenInclude(i => i.Listing)
                .Include(o => o.OrderStatusHistories)
                .FirstOrDefaultAsync(o => o.Id == orderId, ct);
        }

        private static bool IsActorParty(Order order, Guid actorUserId, string actorRole)
        {
            var partyRole = actorRole.Equals("Seller", StringComparison.OrdinalIgnoreCase) ||
                            actorRole.Equals("SellerHandover", StringComparison.OrdinalIgnoreCase)
                ? PartyRole.Seller
                : actorRole.Equals("Buyer", StringComparison.OrdinalIgnoreCase)
                    ? PartyRole.Buyer
                    : (PartyRole?)null;

            return order.OrderParties.Any(p =>
                p.UserId == actorUserId &&
                (!partyRole.HasValue || p.Role == partyRole.Value));
        }

        private bool TryCompleteSale(Order order, DateTime nowUtc)
        {
            if (!order.SellerPaymentConfirmedAt.HasValue ||
                !order.BuyerReceiptConfirmedAt.HasValue ||
                order.Status == OrderStatus.Completed)
            {
                return order.Status == OrderStatus.Completed;
            }

            if (!_stateMachine.CanTransition(OrderType.Sale, order.Status, OrderStatus.Completed))
            {
                return false;
            }

            order.Status = OrderStatus.Completed;
            order.CompletedAt = nowUtc;
            foreach (var item in order.OrderItems)
            {
                if (item.Listing != null)
                {
                    item.Listing.Status = ListingStatus.Sold;
                }
            }

            return true;
        }

        private void AddHistory(
            Order order,
            OrderStatus oldStatus,
            OrderStatus newStatus,
            Guid actorUserId,
            DateTime changedAt,
            string note)
        {
            _uow.Repository<OrderStatusHistory>().Add(new OrderStatusHistory
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                FromStatus = oldStatus,
                ToStatus = newStatus,
                Note = note,
                ChangedByUserId = actorUserId,
                ChangedAt = changedAt
            });
        }

        private void NotifyOtherPartyOfSaleAction(
            Order order,
            Guid actorUserId,
            NotificationType type,
            string title,
            string message)
        {
            foreach (var recipient in order.OrderParties.Where(p => p.UserId != actorUserId))
            {
                _notificationService.Create(
                    recipient.UserId,
                    type,
                    title,
                    message,
                    NotificationLinks.ResolveOrderDetailsUrl(OrderType.Sale, recipient.Role, order.Id),
                    order.Id,
                    "Order");
            }
        }

        private async Task<Result> SaveOrderChangesAsync(CancellationToken ct)
        {
            var hasAmbientTx = _uow.HasActiveTransaction;
            if (!hasAmbientTx)
            {
                await _uow.BeginTransactionAsync(ct);
            }

            try
            {
                await _uow.SaveChangesAsync(ct);
                if (!hasAmbientTx)
                {
                    await _uow.CommitAsync(ct);
                }
                return Result.Ok();
            }
            catch (DbUpdateConcurrencyException)
            {
                if (!hasAmbientTx)
                {
                    await _uow.RollbackAsync(ct);
                }
                return Result.Fail(ErrorCode.Conflict, "This order was modified by another operation. Please refresh and try again.");
            }
            catch
            {
                if (!hasAmbientTx)
                {
                    await _uow.RollbackAsync(ct);
                }
                throw;
            }
        }

        private void NotifyPartiesOnStatusChange(Order order, OrderStatus targetStatus, Guid actorUserId)
        {
            var otherParties = order.OrderParties.Where(p => p.UserId != actorUserId).ToList();
            if (!otherParties.Any()) return;

            var nType = targetStatus switch
            {
                OrderStatus.Confirmed => NotificationType.OrderConfirmed,
                OrderStatus.Shipped => NotificationType.OrderShipped,
                OrderStatus.Delivered => NotificationType.OrderDelivered,
                OrderStatus.Completed => NotificationType.OrderCompleted,
                OrderStatus.Cancelled => NotificationType.OrderCancelled,
                _ => NotificationType.OrderStatusChanged
            };

            var title = $"Order #{order.OrderNumber} {targetStatus}";
            var message = $"Your order #{order.OrderNumber} status has changed to {targetStatus}.";
            foreach (var party in otherParties)
            {
                var url = NotificationLinks.ResolveOrderDetailsUrl(order.Type, party.Role, order.Id);

                _notificationService.Create(
                    party.UserId,
                    nType,
                    title,
                    message,
                    url,
                    order.Id,
                    order.Type == OrderType.Swap ? "SwapOrder" : "Order");
            }
        }
    }
}
