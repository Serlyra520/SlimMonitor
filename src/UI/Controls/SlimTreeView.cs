using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using SlimMonitor.Core;

namespace SlimMonitor.UI.Controls
{
    public class SlimTreeView : TreeView
    {
        private static readonly Brush _selectBgBrush = new SolidBrush(UIColors.NavSelected);
        private static readonly Brush _hoverBrush = new SolidBrush(UIColors.MainBg);
        private static readonly Pen _linePen = new Pen(Color.FromArgb(240, 240, 240)); 

        private Font _baseFont;
        private Font _boldFont;

        // ★★★ 新增：用于手动追踪悬停节点，解决“触角效果没生效”的问题 ★★★
        private TreeNode? _hoverNode;
        private readonly Dictionary<ISensor, (float? Maximum, float? Current, SensorType Type)> _last = new();
        internal void ResetReadings() => _last.Clear();

        // 布局参数
        public int ColValueWidth { get; set; } = 70;  
        public int ColMaxWidth { get; set; } = 70;
        public int RightMargin { get; set; } = 6;    
        public int IconWidth { get; set; } = 20;      

        public SlimTreeView()
        {
            // ★★★ 修复1：移除 AllPaintingInWmPaint，防止黑屏 ★★★
            // 只保留基本的双缓冲设置
            this.SetStyle(
                ControlStyles.OptimizedDoubleBuffer | 
                ControlStyles.ResizeRedraw, true);

            this.DrawMode = TreeViewDrawMode.OwnerDrawText; 
            this.ShowLines = false;
            this.ShowPlusMinus = false; 
            this.FullRowSelect = true;
            this.BorderStyle = BorderStyle.None;
            this.BackColor = Color.White;
            this.ItemHeight = UIUtils.S(32);

            _baseFont = UIFonts.Regular(9);
            _boldFont = UIFonts.Bold(9);
            this.Font = _baseFont;
        }

        public void InvalidateSensorValue(TreeNode node)
        {
            if (node == null || node.Bounds.Height <= 0) return;
            
            // 计算需要重绘的宽度 (必须 >= OnDrawNode 中定义的 rightZoneWidth)
            // ColMaxWidth(70) + ColValueWidth(70) + RightMargin(6) + Spacing(25) + Padding(10) ≈ 181
            // 我们给它一个稍微宽裕一点的整数，确保覆盖所有数值，但绝对不要碰到文字
            int refreshWidth = UIUtils.S(ColMaxWidth + ColValueWidth + RightMargin + 40); 
            
            int safeWidth = this.ClientSize.Width;
            if (refreshWidth > safeWidth) refreshWidth = safeWidth;

            // 计算脏矩形
            Rectangle dirtyRect = new Rectangle(safeWidth - refreshWidth, node.Bounds.Y, refreshWidth, node.Bounds.Height);
            
            this.Invalidate(dirtyRect);
        }

        // ★★★ 新增：鼠标移动时手动触发重绘，确保悬停效果灵敏 ★★★
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            TreeNode currentNode = this.GetNodeAt(e.Location);
            if (currentNode != _hoverNode)
            {
                // 重绘旧的悬停节点（取消高亮）
                if (_hoverNode != null && _hoverNode.Bounds.Height > 0) 
                    this.Invalidate(new Rectangle(0, _hoverNode.Bounds.Y, this.ClientSize.Width, _hoverNode.Bounds.Height));
                
                _hoverNode = currentNode;

                // 重绘新的悬停节点（显示高亮）
                if (_hoverNode != null && _hoverNode.Bounds.Height > 0)
                    this.Invalidate(new Rectangle(0, _hoverNode.Bounds.Y, this.ClientSize.Width, _hoverNode.Bounds.Height));
            }
        }

        // ★★★ 新增：鼠标离开控件时清除悬停状态 ★★★
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverNode != null)
            {
                this.Invalidate(new Rectangle(0, _hoverNode.Bounds.Y, this.ClientSize.Width, _hoverNode.Bounds.Height));
                _hoverNode = null;
            }
        }

        // ★★★ 新增：右键点击自动选中节点 ★★★
        protected override void OnMouseDown(MouseEventArgs e)
        {
            // 如果是右键，先尝试找到鼠标位置的节点并选中它
            if (e.Button == MouseButtons.Right)
            {
                var node = this.GetNodeAt(e.X, e.Y);
                if (node != null)
                {
                    this.SelectedNode = node;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            // 1. 基础防呆检查
            if (e.Node == null || e.Bounds.Height <= 0 || e.Bounds.Width <= 0) return;

            var g = e.Graphics;
            // 恢复高质量绘图设置
            g.SmoothingMode = SmoothingMode.HighQuality; 
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int w = this.ClientSize.Width; 
            Rectangle fullRow = new Rectangle(0, e.Bounds.Y, w, this.ItemHeight);

            // 2. 绘制背景 (处理选中/悬停)
            bool isSelected = (e.State & TreeNodeStates.Selected) != 0;
            bool isHot = (e.Node == _hoverNode); 

            if (isSelected) g.FillRectangle(_selectBgBrush, fullRow);
            else if (isHot) g.FillRectangle(_hoverBrush, fullRow);
            else g.FillRectangle(Brushes.White, fullRow); // 显式擦除背景

            if (!isSelected)
                g.DrawLine(_linePen, 0, fullRow.Bottom - 1, w, fullRow.Bottom - 1);

            // 3. 计算关键坐标
            int baseIndent = e.Node.Level * UIUtils.S(20);
            Rectangle chevronRect = new Rectangle(baseIndent + UIUtils.S(5), fullRow.Y, UIUtils.S(IconWidth), fullRow.Height);

            // --- 定义“右侧禁区” (数值列占用区域) ---
            // Max列 + Value列 + 间距 + 右边距
            int rightZoneWidth = UIUtils.S(ColMaxWidth + ColValueWidth + RightMargin + 25); 
            int rightZoneStart = w - rightZoneWidth;

            // 计算具体的列坐标
            int xMax = w - UIUtils.S(RightMargin) - UIUtils.S(25) - UIUtils.S(ColMaxWidth);
            Rectangle maxRect = new Rectangle(xMax, fullRow.Y, UIUtils.S(ColMaxWidth), fullRow.Height);
            
            int xValue = xMax - UIUtils.S(20) - UIUtils.S(ColValueWidth);
            Rectangle valRect = new Rectangle(xValue, fullRow.Y, UIUtils.S(ColValueWidth), fullRow.Height);

            // 4. 绘制折叠图标
            if (e.Node.Nodes.Count > 0) DrawChevron(g, chevronRect, e.Node.IsExpanded);

            // 5. 绘制右侧数值 (仅传感器)
            if (e.Node.Tag is ISensor sensor)
            {
                var monitor = SlimMonitor.SystemServices.HardwareMonitor.Instance;
                if (monitor != null && Monitor.TryEnter(monitor.SyncLock))
                {
                    try { _last[sensor] = (sensor.Max, sensor.Value, sensor.SensorType); }
                    finally { Monitor.Exit(monitor.SyncLock); }
                }
                var (maximum, current, type) = _last.GetValueOrDefault(sensor);
                string maxStr = FormatValue(maximum, type);
                TextRenderer.DrawText(g, maxStr, _baseFont, maxRect, Color.DimGray, 
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);

                string valStr = FormatValue(current, type);
                Color valColor = GetColorByType(type);
                TextRenderer.DrawText(g, valStr, _baseFont, valRect, valColor, 
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
            }

            // 6. 绘制左侧文本 (核心修复)
            Color txtColor;
            Font font;

            // 样式选择
            if (e.Node.Tag is IHardware) { font = _boldFont; txtColor = Color.FromArgb(20, 20, 20); }
            else if (e.Node.Tag is ISensor) { font = _baseFont; txtColor = Color.Black; }
            else { font = _boldFont; txtColor = Color.FromArgb(30, 30, 30); }

            int textStartX = chevronRect.Right + UIUtils.S(5);

            // ★★★ 核心修复逻辑 ★★★
            // ★★★ 修复开始 ★★★
            Rectangle textRect;
            // 基础 Flag：垂直居中 | 左对齐 | 单行 | 不显示前缀符号(&)
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

            // 区分处理
            if (e.Node.Tag is ISensor)
            {
                // 传感器：必须避让右侧数值区，并在不够时显示省略号
                int maxTextWidth = rightZoneStart - textStartX - UIUtils.S(10);
                if (maxTextWidth < 10) maxTextWidth = 10;
                
                textRect = new Rectangle(textStartX, fullRow.Y, maxTextWidth, fullRow.Height);
                
                // ★ 关键：只有传感器才加省略号 ★
                flags |= TextFormatFlags.EndEllipsis; 
            }
            else
            {
                flags |= TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

                int maxTextWidth = w - UIUtils.S(RightMargin) - textStartX;
                textRect = new Rectangle(textStartX, fullRow.Y, maxTextWidth, fullRow.Height);
            }
            
            // 使用动态计算的 flags 绘制
            TextRenderer.DrawText(g, e.Node.Text, font, textRect, txtColor, flags);
            // ★★★ 修复结束 ★★★
        }
        private void DrawChevron(Graphics g, Rectangle rect, bool expanded)
        {
            int cx = rect.X + rect.Width / 2;
            int cy = rect.Y + rect.Height / 2;
            int size = UIUtils.S(4);

            var p = UIUtils.GetPen(Color.Gray, 1.5f);
            {
                if (expanded) // V
                {
                    g.DrawLine(p, cx - size, cy - 2, cx, cy + 3);
                    g.DrawLine(p, cx, cy + 3, cx + size, cy - 2);
                }
                else // >
                {
                    g.DrawLine(p, cx - 2, cy - size, cx + 2, cy);
                    g.DrawLine(p, cx + 2, cy, cx - 2, cy + size);
                }
            }
        }

        private Color GetColorByType(SensorType type)
        {
            switch (type) {
                case SensorType.Temperature: return UIColors.TextWarn;
                case SensorType.Load: return UIColors.Primary;
                case SensorType.Power: return Color.Purple;
                case SensorType.Clock: return Color.DarkBlue;
                // ★★★ 修改：默认颜色改为绿色 ★★★
                default: return UIColors.Primary; // ForestGreen
            }
        }

        private string FormatValue(float? val, SensorType type)
        {
            if (!val.HasValue) return "-";
            float v = val.Value;

            // 1. 数据类特殊处理 (LHM 单位转 Bytes)
            if (type == SensorType.Data) return MetricUtils.FormatDataSize((double)v * 1073741824.0);
            if (type == SensorType.SmallData) return MetricUtils.FormatDataSize((double)v * 1048576.0);

            if (type == SensorType.Throughput) return MetricUtils.FormatDataSize(v, "/s");
            if (type == SensorType.Clock) return $"{v / 1000f:0.0} GHz";
            return v.ToString(type == SensorType.Fan ? "0" : "0.##") + ExtraMetric.UnitOf(type.ToString());
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            var node = this.GetNodeAt(e.X, e.Y);
            if (node != null && node.Nodes.Count > 0)
            {
                // 计算左侧图标的有效点击区域
                int baseIndent = node.Level * UIUtils.S(20);
                // 给图标左右各加一点缓冲区域方便点击
                int clickAreaStart = baseIndent;
                int clickAreaEnd = baseIndent + UIUtils.S(IconWidth) + UIUtils.S(15);

                // 如果点击了左侧图标区域
                if (e.X >= clickAreaStart && e.X <= clickAreaEnd) 
                {
                    if (node.IsExpanded) node.Collapse(); else node.Expand();
                }
            }
        }

    }
}
