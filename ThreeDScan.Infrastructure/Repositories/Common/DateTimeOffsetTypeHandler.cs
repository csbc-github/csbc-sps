using System.Data;
using Dapper;

namespace ThreeDScan.Infrastructure.Repositories.Common;

/// <summary>
/// DateTimeOffset 與 timestamptz 的轉換：寫入轉 UTC，讀出轉回本地時區。
/// </summary>
/// <remarks>
/// Npgsql 只接受 offset 為 0 的 DateTimeOffset 寫入 timestamptz，而程式一律用 <c>DateTimeOffset.Now</c>。
/// DAS 以全域開關 EnableLegacyTimestampBehavior 處理，這裡不採用，以免影響同一行程的其他元件。
/// </remarks>
public sealed class DateTimeOffsetTypeHandler : SqlMapper.TypeHandler<DateTimeOffset>
{
    /// <inheritdoc />
    public override void SetValue(IDbDataParameter parameter, DateTimeOffset value)
    {
        parameter.Value = value.ToUniversalTime();
    }

    /// <inheritdoc />
    public override DateTimeOffset Parse(object value)
    {
        return value switch
        {
            DateTimeOffset offset => offset.ToLocalTime(),
            // timestamptz 預設讀成 Kind=Utc；DAS 元件若開啟舊版時間行為則為 Kind=Local，兩者都能正確轉換。
            DateTime time => new DateTimeOffset(time).ToLocalTime(),
            _ => throw new DataException($"無法將 {value.GetType()} 轉為 DateTimeOffset。"),
        };
    }
}
