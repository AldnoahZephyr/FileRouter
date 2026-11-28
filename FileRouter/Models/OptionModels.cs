using System;
using System.Collections.Generic;
using FileRouter.Common;

namespace FileRouter.Models
{
    /// <summary>路由规则：文件列表项（仅“文件夹”类型规则使用）</summary>
    public class RuleFileItem
    {
        public long Id { get; set; }
        public long RuleId { get; set; }
        /// <summary>文件名，支持 * 通配符</summary>
        public string FileName { get; set; }
        /// <summary>是否保留原文件（默认 true）</summary>
        public bool KeepSource { get; set; }

        public RuleFileItem()
        {
            FileName = string.Empty;
            KeepSource = true;
        }

        public RuleFileItem Clone()
        {
            return new RuleFileItem { Id = Id, RuleId = RuleId, FileName = FileName, KeepSource = KeepSource };
        }
    }

    /// <summary>排除文件项</summary>
    public class TargetExcludeItem
    {
        public long Id { get; set; }
        public long TargetId { get; set; }
        /// <summary>文件名，支持 * 通配符</summary>
        public string FileName { get; set; }

        public TargetExcludeItem()
        {
            FileName = string.Empty;
        }
    }

    /// <summary>路由目标</summary>
    public class RouteTarget
    {
        public long Id { get; set; }
        public long RuleId { get; set; }
        /// <summary>路由名称，同一规则下不可重复</summary>
        public string TargetName { get; set; }
        /// <summary>目标文件夹绝对路径，支持日期通配符</summary>
        public string TargetPath { get; set; }
        /// <summary>是否解压（仅“文件”类型规则有效）</summary>
        public ExtractOption IsExtract { get; set; }
        /// <summary>
        /// 是否保留压缩包（v2.3 新增）。仅在「是否解压 = 是」时有意义：
        /// true（默认）= 解压后把压缩包也写进目标目录；false = 只写解压出来的文件，压缩包不落目标目录。
        /// 注意永远是「不写」而不是「写了再删」—— 源文件本身绝不会被删除。
        /// </summary>
        public bool KeepArchive { get; set; }
        /// <summary>筛选文件方式（v2.3 新增）：排除文件（默认）/ 保留文件</summary>
        public TargetFilterMode FilterMode { get; set; }
        public int SortIndex { get; set; }
        /// <summary>
        /// 筛选文件列表。含义由 <see cref="FilterMode"/> 决定：排除模式下命中的不写进目标目录，
        /// 保留模式下只有命中的才写；列表为空表示不筛选。
        /// 判定发生在写入之前，作用范围**仅限本次路由进来的文件**（解压出来的 / 从源复制移动过来的），
        /// 目标目录原有文件不参与、也不会被覆盖或删除。
        /// </summary>
        public List<TargetExcludeItem> ExcludeItems { get; set; }

        public RouteTarget()
        {
            TargetName = string.Empty;
            TargetPath = string.Empty;
            IsExtract = ExtractOption.No;
            KeepArchive = true;
            FilterMode = TargetFilterMode.Exclude;
            ExcludeItems = new List<TargetExcludeItem>();
        }

        public RouteTarget Clone()
        {
            var t = new RouteTarget
            {
                Id = Id,
                RuleId = RuleId,
                TargetName = TargetName,
                TargetPath = TargetPath,
                IsExtract = IsExtract,
                KeepArchive = KeepArchive,
                FilterMode = FilterMode,
                SortIndex = SortIndex,
                ExcludeItems = new List<TargetExcludeItem>()
            };
            foreach (var e in ExcludeItems)
            {
                t.ExcludeItems.Add(new TargetExcludeItem { Id = e.Id, TargetId = e.TargetId, FileName = e.FileName });
            }
            return t;
        }
    }

    /// <summary>路由规则</summary>
    public class RouteRule
    {
        public long Id { get; set; }
        /// <summary>分类一（可空）</summary>
        public string Category1 { get; set; }
        /// <summary>分类二（可空；不为空时分类一不可为空）</summary>
        public string Category2 { get; set; }
        /// <summary>规则名称，必填且唯一</summary>
        public string RuleName { get; set; }
        /// <summary>备注（可空，仅供人工标注，不参与任何逻辑判断）</summary>
        public string Remark { get; set; }
        public RuleType RuleType { get; set; }
        /// <summary>源文件/文件夹绝对路径，支持 * 与日期通配符</summary>
        public string SourcePath { get; set; }

        /// <summary>
        /// 源位置（v2.8）：本地路径（默认）/ 远程服务器。
        /// 远程时 <see cref="SourcePath"/> 填「相对于服务器根路径的远程路径」，而不是本地绝对路径。
        /// </summary>
        public SourceLocation SourceKind { get; set; }

        /// <summary>远程服务器 Id（<see cref="SourceKind"/> = Remote 时有效；0 = 未选择）</summary>
        public long RemoteServerId { get; set; }

        /// <summary>
        /// 远程服务器名称（**不持久化**）：列表与编辑窗从服务器表填充，仅用于展示与提示。
        /// 执行期一律按 <see cref="RemoteServerId"/> 现查，不依赖这个字段。
        /// </summary>
        public string RemoteServerName { get; set; }

        public EnableStatus Status { get; set; }
        public DateTime CreateTime { get; set; }
        public DateTime UpdateTime { get; set; }

        public List<RuleFileItem> FileItems { get; set; }
        public List<RouteTarget> Targets { get; set; }

        public RouteRule()
        {
            Category1 = string.Empty;
            Category2 = string.Empty;
            RuleName = string.Empty;
            Remark = string.Empty;
            SourcePath = string.Empty;
            SourceKind = SourceLocation.Local;
            RemoteServerId = 0;
            RemoteServerName = string.Empty;
            Status = EnableStatus.Enabled;
            FileItems = new List<RuleFileItem>();
            Targets = new List<RouteTarget>();
        }

        /// <summary>源是否在远程服务器上（v2.8）</summary>
        public bool IsRemote
        {
            get { return SourceKind == SourceLocation.Remote; }
        }

        /// <summary>源位置的展示文案：本地 / 远程（服务器名）</summary>
        public string SourceLocationText
        {
            get
            {
                if (!IsRemote) return "本地";
                return string.IsNullOrWhiteSpace(RemoteServerName)
                    ? "远程"
                    : "远程（" + RemoteServerName + "）";
            }
        }

        /// <summary>界面显示名（含分类）</summary>
        public string DisplayName
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(Category1)) parts.Add(Category1.Trim());
                if (!string.IsNullOrWhiteSpace(Category2)) parts.Add(Category2.Trim());
                parts.Add(RuleName);
                return string.Join(" / ", parts);
            }
        }
    }
}
