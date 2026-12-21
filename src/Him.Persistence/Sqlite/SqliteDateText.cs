using System;
using System.Globalization;

namespace Him.Persistence.Sqlite
{
    public static class SqliteDateText
    {
        public static string Format(DateTime value)
        {
            return NormalizeUtc(value).ToString("O", CultureInfo.InvariantCulture);
        }

        public static object? FormatNullable(DateTime? value)
        {
            return value.HasValue ? Format(value.Value) : null;
        }

        public static DateTime Parse(string text)
        {
            var parsed = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            if (parsed.Kind == DateTimeKind.Utc)
            {
                return parsed;
            }

            if (parsed.Kind == DateTimeKind.Local)
            {
                return parsed.ToUniversalTime();
            }

            return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        }

        public static long ToUnixMilliseconds(DateTime value)
        {
            return new DateTimeOffset(NormalizeUtc(value)).ToUnixTimeMilliseconds();
        }

        public static DateTime NormalizeUtc(DateTime value)
        {
            if (value.Kind == DateTimeKind.Utc)
            {
                return value;
            }

            if (value.Kind == DateTimeKind.Local)
            {
                return value.ToUniversalTime();
            }

            return DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
    }
}
