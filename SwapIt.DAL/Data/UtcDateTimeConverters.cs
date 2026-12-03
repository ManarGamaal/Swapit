using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System;

namespace SwapIt.DAL.Data
{
    internal sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
    {
        public UtcDateTimeConverter()
            : base(
                value => DateTimeNormalization.ToUtc(value),
                value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
        {
        }
    }

    internal sealed class NullableUtcDateTimeConverter : ValueConverter<DateTime?, DateTime?>
    {
        public NullableUtcDateTimeConverter()
            : base(
                value => value.HasValue ? DateTimeNormalization.ToUtc(value.Value) : value,
                value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value)
        {
        }
    }

    internal sealed class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, DateTimeOffset>
    {
        public UtcDateTimeOffsetConverter()
            : base(
                value => value.ToUniversalTime(),
                value => value.ToUniversalTime())
        {
        }
    }

    internal sealed class NullableUtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset?, DateTimeOffset?>
    {
        public NullableUtcDateTimeOffsetConverter()
            : base(
                value => value.HasValue ? value.Value.ToUniversalTime() : value,
                value => value.HasValue ? value.Value.ToUniversalTime() : value)
        {
        }
    }
}
