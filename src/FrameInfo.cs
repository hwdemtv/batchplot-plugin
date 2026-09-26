// FrameInfo.cs — 数据结构（M0 拆分自 BPPlot.cs）
// FrameInfo：一个待出图图框；EntBox：模型空间实体外接框缓存项；Media：设备毫米纸张
using System;
using Autodesk.AutoCAD.DatabaseServices;

namespace BpPlot
{
    // 版本号：对话框标题/命令行输出/关于框统一引用
    public static class BpVersion
    {
        public const string Number = "0.8";
    }

    public class FrameInfo
    {
        public double MinX, MinY, MaxX, MaxY;
        public string Number;     // 图号
        public string Title;      // 图名
        public string Rev;        // 版次（v0.8：模板识别后带出，供对话框批量编辑/重编）
        public string Date;       // 日期
        public int Scale;         // 图框内比例分母；0 = 使用全局比例
        public int SortPriority;  // 块模板 sortPriority（收集时随块名带出；出图顺序第一键）
        public string BlockName;  // 图框块名（多段线框为 null；模板匹配/inset 用）
        public string NameOverride; // 对话框指定的文件名（优先于模板）
        public ObjectId SourceId; // 图框实体（空窗检查时按模式排除自身）
        public bool FromAuto;     // 自动识别的图框（空窗判定排除图框自身；手选图框自身即内容）
        public double AreaX { get { return (MaxX - MinX) * (MaxY - MinY); } }
    }

    // 模型空间实体外接框缓存（可见性检查 / BPSPLIT 共用，避免逐框全量重算 GeometricExtents）
    public class EntBox
    {
        public ObjectId Id;
        public double MinX, MinY, MaxX, MaxY;
    }

    public class Media
    {
        public string CanonicalName;
        public double W, H;
    }
}
