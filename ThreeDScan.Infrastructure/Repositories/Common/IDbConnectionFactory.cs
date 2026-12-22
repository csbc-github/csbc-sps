using System.Data.Common;

namespace ThreeDScan.Infrastructure.Repositories.Common;

/// <summary>資料庫連線工廠（作法同 DAS.Repository）。</summary>
public interface IDbConnectionFactory
{
    /// <summary>建立尚未開啟的連線；由呼叫端釋放，Dapper 會自動開啟。</summary>
    DbConnection CreateConnection();
}
