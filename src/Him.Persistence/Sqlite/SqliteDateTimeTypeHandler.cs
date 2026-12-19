using System;
using System.Data;
using Dapper;

namespace Him.Persistence.Sqlite
{
    public sealed class SqliteDateTimeTypeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override void SetValue(IDbDataParameter parameter, DateTime value)
        {
            parameter.DbType = DbType.String;
            parameter.Value = SqliteDateText.Format(value);
        }

        public override DateTime Parse(object value)
        {
            switch (value)
            {
                case string text:
                    return SqliteDateText.Parse(text);
                case DateTime dateTime:
                    return SqliteDateText.NormalizeUtc(dateTime);
                default:
                    return SqliteDateText.NormalizeUtc(Convert.ToDateTime(value));
            }
        }
    }
}
