using System.Data.Common;
using Dapper;
using Npgsql;

namespace ThreeDScan.Infrastructure.Repositories.Common;

/// <summary>PostgreSQL 連線工廠；連線池由 Npgsql 依連線字串管理。</summary>
public sealed class NpgsqlConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    static NpgsqlConnectionFactory()
    {
        // 先移除 Dapper 內建對應，否則寫入時不會經過自訂處理器。
        SqlMapper.RemoveTypeMap(typeof(DateTimeOffset));
        SqlMapper.RemoveTypeMap(typeof(DateTimeOffset?));
        SqlMapper.AddTypeHandler(new DateTimeOffsetTypeHandler());
    }

    /// <summary>建立連線工廠。</summary>
    /// <param name="connectionString">PostgreSQL 連線字串。</param>
    public NpgsqlConnectionFactory(string connectionString)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    }

    /// <inheritdoc />
    public DbConnection CreateConnection()
    {
        return new NpgsqlConnection(_connectionString);
    }
}
