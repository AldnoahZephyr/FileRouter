using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Text;
using FileRouter.Common;
using FileRouter.Models;

namespace FileRouter.Data
{
    /// <summary>
    /// 远程服务器仓储（v2.8）：SMB / FTP / SFTP 的地址与凭据。
    ///
    /// 密码在**写库时加密、读库时解密**（<see cref="SecretProtector"/>），
    /// 因此调用方拿到的 <see cref="RemoteServer.Password"/> 始终是明文，
    /// 不需要在界面/协议层再关心加解密。
    /// </summary>
    public class RemoteServerRepository
    {
        private const string SelectColumns =
            "Id, Name, ServerType, Host, Port, RootPath, Account, Password, Remark, FtpsMode, CreateTime, UpdateTime";

        #region 查询

        /// <summary>
        /// 按条件查询（支持排序与分页）。typeFilter &lt; 0 表示不限类型；
        /// pageSize &lt;= 0 表示不分页返回全部。
        /// </summary>
        public List<RemoteServer> Query(string name, int typeFilter,
            string sortColumn, bool sortDescending, int pageSize, int offset)
        {
            var sql = new StringBuilder("SELECT " + SelectColumns + " FROM RemoteServer WHERE 1=1");
            var ps = new List<SQLiteParameter>();
            AppendFilter(sql, ps, name, typeFilter);
            sql.Append(OrderByClause(sortColumn, sortDescending));
            if (pageSize > 0)
            {
                sql.Append(" LIMIT " + pageSize);
                if (offset > 0) sql.Append(" OFFSET " + offset);
            }
            return SqliteHelper.QueryList(sql.ToString(), MapServer, ps.ToArray());
        }

        /// <summary>统计符合条件的总数（分页用）</summary>
        public int Count(string name, int typeFilter)
        {
            var sql = new StringBuilder("SELECT COUNT(1) FROM RemoteServer WHERE 1=1");
            var ps = new List<SQLiteParameter>();
            AppendFilter(sql, ps, name, typeFilter);
            return SqliteHelper.ToInt(SqliteHelper.ExecuteScalar(sql.ToString(), ps.ToArray()));
        }

        private static void AppendFilter(StringBuilder sql, List<SQLiteParameter> ps, string name, int typeFilter)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                sql.Append(" AND Name LIKE @n");
                ps.Add(SqliteHelper.P("@n", "%" + name.Trim() + "%"));
            }
            if (typeFilter >= 0)
            {
                sql.Append(" AND ServerType = @t");
                ps.Add(SqliteHelper.P("@t", typeFilter));
            }
        }

        /// <summary>拼装 ORDER BY（列名走白名单，避免拼接注入）</summary>
        private static string OrderByClause(string sortColumn, bool sortDescending)
        {
            if (string.IsNullOrWhiteSpace(sortColumn))
            {
                // 默认：类型 → 名称（都是升序），Id 倒序兜底，保证分页稳定
                return " ORDER BY ServerType ASC, Name COLLATE NOCASE ASC, Id DESC";
            }

            string col;
            switch (sortColumn.Trim())
            {
                case "Name": col = "Name COLLATE NOCASE"; break;
                case "ServerType": col = "ServerType"; break;
                case "Host": col = "Host COLLATE NOCASE"; break;
                case "Port": col = "Port"; break;
                case "Account": col = "Account COLLATE NOCASE"; break;
                case "UpdateTime": col = "UpdateTime"; break;
                case "Id": col = "Id"; break;
                default: col = "Name COLLATE NOCASE"; break;
            }
            return " ORDER BY " + col + (sortDescending ? " DESC" : " ASC") + ", Id DESC";
        }

        public RemoteServer GetById(long id)
        {
            var list = SqliteHelper.QueryList(
                "SELECT " + SelectColumns + " FROM RemoteServer WHERE Id = @id",
                MapServer, SqliteHelper.P("@id", id));
            return list.Count == 0 ? null : list[0];
        }

        /// <summary>全部服务器（含密码明文），供执行期解析用</summary>
        public List<RemoteServer> GetAll()
        {
            return SqliteHelper.QueryList(
                "SELECT " + SelectColumns + " FROM RemoteServer ORDER BY ServerType ASC, Name COLLATE NOCASE ASC",
                MapServer);
        }

        /// <summary>
        /// 下拉选择用的轻量列表：**不解密密码**，只取界面要显示的字段。
        /// （服务器列表可能每打开一次编辑窗就取一次，没必要为每一行做 DPAPI 解密）
        /// </summary>
        public List<RemoteServer> GetAllForPick()
        {
            return SqliteHelper.QueryList(
                "SELECT Id, Name, ServerType, Host, Port, RootPath, Account, '' AS Password, Remark, FtpsMode, CreateTime, UpdateTime " +
                "FROM RemoteServer ORDER BY ServerType ASC, Name COLLATE NOCASE ASC",
                MapServer);
        }

        /// <summary>批量取（引用校验、规则载入用），返回带明文密码的完整对象</summary>
        public List<RemoteServer> GetByIds(IEnumerable<long> ids)
        {
            var idList = new List<long>(ids ?? new long[0]);
            if (idList.Count == 0) return new List<RemoteServer>();

            var result = new List<RemoteServer>();
            foreach (long[] chunk in SqliteHelper.ChunkIds(idList))
            {
                SQLiteParameter[] ps;
                string inList = SqliteHelper.InList(chunk, out ps);
                result.AddRange(SqliteHelper.QueryList(
                    "SELECT " + SelectColumns + " FROM RemoteServer WHERE Id IN (" + inList + ")",
                    MapServer, ps));
            }
            return result;
        }

        /// <summary>名称是否重复（排除指定 Id）</summary>
        public bool ExistsName(string name, long excludeId)
        {
            object o = SqliteHelper.ExecuteScalar(
                "SELECT COUNT(1) FROM RemoteServer WHERE Name = @n COLLATE NOCASE AND Id <> @id",
                SqliteHelper.P("@n", (name ?? string.Empty).Trim()), SqliteHelper.P("@id", excludeId));
            return SqliteHelper.ToLong(o) > 0;
        }

        /// <summary>
        /// 「同类型 + 同 IP + 同端口 + 同账户」是否已存在（排除指定 Id）。
        ///
        /// 端口按**有效端口**比较：配置里留空（0）等价于该类型的默认端口，
        /// 这样「留空」和「显式填 445」会被正确判为重复，而不会一存两条。
        ///
        /// v2.8.2：默认端口**按库里每一行自己的类型与 FTPS 模式算**（不能拿输入的默认端口去套，
        /// 否则「FTPS 隐式 + 端口留空(990)」会跟「FTPS 显式 + 端口留空(21)」互相误判）。
        /// 这段 CASE 与 <see cref="FileRouter.Common.EnumText.DefaultPort(RemoteServerType, FtpsEncryptionMode)"/>
        /// 必须保持一致 —— 改一处就要改另一处。
        /// </summary>
        public bool ExistsEndpoint(RemoteServer server, long excludeId)
        {
            if (server == null) return false;
            object o = SqliteHelper.ExecuteScalar(
                @"SELECT COUNT(1) FROM RemoteServer
                  WHERE Id <> @id
                    AND ServerType = @type
                    AND Host = @host COLLATE NOCASE
                    AND Account = @account COLLATE NOCASE
                    AND (CASE WHEN Port > 0 THEN Port
                              WHEN ServerType = 3 AND FtpsMode = 1 THEN 990
                              WHEN ServerType = 3 THEN 21
                              WHEN ServerType = 0 THEN 445
                              WHEN ServerType = 1 THEN 21
                              ELSE 22 END) = @port",
                SqliteHelper.P("@id", excludeId),
                SqliteHelper.P("@type", (int)server.ServerType),
                SqliteHelper.P("@host", (server.Host ?? string.Empty).Trim()),
                SqliteHelper.P("@account", (server.Account ?? string.Empty).Trim()),
                SqliteHelper.P("@port", server.EffectivePort));
            return SqliteHelper.ToLong(o) > 0;
        }

        /// <summary>
        /// 被**已启用**的规则引用了几条（v2.8）。
        /// 规则停用时不阻止删除服务器，但启用中的规则一旦失去服务器就跑不起来了，因此删除前必须拦。
        /// </summary>
        public int CountEnabledRuleRefs(long serverId)
        {
            object o = SqliteHelper.ExecuteScalar(
                "SELECT COUNT(1) FROM RouteRule WHERE RemoteServerId = @id AND Status = @st",
                SqliteHelper.P("@id", serverId),
                SqliteHelper.P("@st", (int)EnableStatus.Enabled));
            return SqliteHelper.ToInt(o);
        }

        /// <summary>被规则引用了几条（含停用，删除确认里展示用）</summary>
        public int CountAllRuleRefs(long serverId)
        {
            object o = SqliteHelper.ExecuteScalar(
                "SELECT COUNT(1) FROM RouteRule WHERE RemoteServerId = @id",
                SqliteHelper.P("@id", serverId));
            return SqliteHelper.ToInt(o);
        }

        #endregion

        #region 写入

        public long Insert(RemoteServer server)
        {
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            long id = SqliteHelper.ExecuteInsert(
                @"INSERT INTO RemoteServer(Name, ServerType, Host, Port, RootPath, Account, Password, Remark, FtpsMode, CreateTime, UpdateTime)
                  VALUES(@n, @t, @h, @p, @r, @a, @pw, @rm, @fm, @ct, @ut); SELECT last_insert_rowid();",
                SqliteHelper.P("@n", (server.Name ?? string.Empty).Trim()),
                SqliteHelper.P("@t", (int)server.ServerType),
                SqliteHelper.P("@h", (server.Host ?? string.Empty).Trim()),
                SqliteHelper.P("@p", server.Port),
                SqliteHelper.P("@r", (server.RootPath ?? string.Empty).Trim()),
                SqliteHelper.P("@a", (server.Account ?? string.Empty).Trim()),
                SqliteHelper.P("@pw", SecretProtector.Protect(server.Password)),
                SqliteHelper.P("@rm", server.Remark ?? string.Empty),
                SqliteHelper.P("@fm", (int)server.FtpsMode),
                SqliteHelper.P("@ct", now),
                SqliteHelper.P("@ut", now));
            server.Id = id;
            return id;
        }

        public void Update(RemoteServer server)
        {
            SqliteHelper.ExecuteNonQuery(
                @"UPDATE RemoteServer SET Name=@n, ServerType=@t, Host=@h, Port=@p, RootPath=@r,
                  Account=@a, Password=@pw, Remark=@rm, FtpsMode=@fm, UpdateTime=@ut
                  WHERE Id=@id",
                SqliteHelper.P("@n", (server.Name ?? string.Empty).Trim()),
                SqliteHelper.P("@t", (int)server.ServerType),
                SqliteHelper.P("@h", (server.Host ?? string.Empty).Trim()),
                SqliteHelper.P("@p", server.Port),
                SqliteHelper.P("@r", (server.RootPath ?? string.Empty).Trim()),
                SqliteHelper.P("@a", (server.Account ?? string.Empty).Trim()),
                SqliteHelper.P("@pw", SecretProtector.Protect(server.Password)),
                SqliteHelper.P("@rm", server.Remark ?? string.Empty),
                SqliteHelper.P("@fm", (int)server.FtpsMode),
                SqliteHelper.P("@ut", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                SqliteHelper.P("@id", server.Id));
        }

        public void Delete(long id)
        {
            SqliteHelper.ExecuteNonQuery("DELETE FROM RemoteServer WHERE Id = @id", SqliteHelper.P("@id", id));
        }

        /// <summary>
        /// 规则被删/改成本地后，把悬空的 RemoteServerId 归零。
        /// （引用完整性靠代码维持：SQLite 外键在本项目里没启用）
        ///
        /// ⚠ 必须连 <c>SourceKind</c> 一起归 0：只清 Id 会留下「源位置=远程、却没有服务器」的
        /// 半截规则 —— 界面上看着像远程，执行期每轮都取不到服务器，而且这种规则还不合法，
        /// 等于把一条永远跑不起来的配置留在库里（E2E 场景 U17 就是盯这个）。
        /// </summary>
        public void ClearDanglingReferences()
        {
            SqliteHelper.ExecuteNonQuery(
                "UPDATE RouteRule SET RemoteServerId = 0, SourceKind = 0 " +
                "WHERE RemoteServerId <> 0 AND RemoteServerId NOT IN (SELECT Id FROM RemoteServer)");
        }

        #endregion

        private static RemoteServer MapServer(System.Data.DataRow row)
        {
            return new RemoteServer
            {
                Id = SqliteHelper.ToLong(row["Id"]),
                Name = SqliteHelper.ToStr(row["Name"]),
                ServerType = (RemoteServerType)SqliteHelper.ToInt(row["ServerType"]),
                Host = SqliteHelper.ToStr(row["Host"]),
                Port = SqliteHelper.ToInt(row["Port"]),
                RootPath = SqliteHelper.ToStr(row["RootPath"]),
                Account = SqliteHelper.ToStr(row["Account"]),
                // 库里的密文在这里解密，上层拿到的永远是明文
                Password = SecretProtector.Unprotect(SqliteHelper.ToStr(row["Password"])),
                Remark = SqliteHelper.ToStr(row["Remark"]),
                FtpsMode = (FtpsEncryptionMode)SqliteHelper.ToInt(row["FtpsMode"]),
                CreateTime = SqliteHelper.ToDate(row["CreateTime"]),
                UpdateTime = SqliteHelper.ToDate(row["UpdateTime"])
            };
        }
    }
}
