using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;
using SlimMonitor;
using SlimMonitor.src.SystemServices;
using SlimMonitor.src.Core;
using SlimMonitor.src.UI.Controls;

namespace SlimMonitor.src.UI
{
    public class HardwareInfoForm : Form
    {
        private readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 180 };
        private readonly HashSet<string> _expanded = new();
        private bool _waiting, _filtering;
        private LiteTreeView _tree;
        private System.Windows.Forms.Timer _refreshTimer;
        private Panel _headerPanel;
         private TextBox _searchInput;
        
        private Settings _settings = Settings.Load();
        
        private string T(string en, string zh) => _settings.Language.ToLower().StartsWith("zh") ? zh : en; 

        public HardwareInfoForm()
        {
            this.Text = T("SlimMonitor - Hardware Info", "SlimMonitor - 系统硬件详情");
            this.Size = new Size(UIUtils.S(600), UIUtils.S(620)); // 稍微加宽一点
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.White;
            this.Icon = Properties.Resources.AppIcon;

            // 搜索栏
            var pnlToolbar = new Panel { Dock = DockStyle.Top, Height = UIUtils.S(60), Padding = UIUtils.S(new Padding(20, 17, 20, 12)), BackColor = UIColors.MainBg };
            _searchInput = new TextBox { 
                Dock = DockStyle.Fill, 
                BorderStyle = BorderStyle.None, BackColor = UIColors.MainBg, ForeColor = UIColors.TextMain,
                Font = new Font("Microsoft YaHei UI", 9f), 
                PlaceholderText = T("Search sensor name...", "搜索传感器名称...") 
            };
            _searchInput.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
            _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); RebuildTree(_searchInput.Text.Trim()); };
            DpiChanged += (_, _) => { UIUtils.ScaleFactor = DeviceDpi / 96f; _headerPanel?.Invalidate(); };
            pnlToolbar.Controls.Add(_searchInput);

            // 表头
            _headerPanel = new Panel { Dock = DockStyle.Top, Height = UIUtils.S(36), BackColor = UIColors.GroupHeader };
            _headerPanel.Paint += HeaderPanel_Paint;
            _headerPanel.Resize += (s, e) => _headerPanel.Invalidate();

            // --- 这里的菜单定义代码需要完全替换 ---
            _tree = new LiteTreeView { Dock = DockStyle.Fill };
            
            var cms = new ContextMenuStrip();
            
            // 1. 定义菜单项 (保留引用以便后续控制显示)
            var itemCopyName = cms.Items.Add(T("Copy Name", "复制名称"), null, (s, e) => CopyInfo("Name"));
            var itemCopyId = cms.Items.Add(T("Copy ID", "复制传感器ID"), null, (s, e) => CopyInfo("ID"));
            var itemCopyVal = cms.Items.Add(T("Copy Value", "复制数值"), null, (s, e) => CopyInfo("Value"));
            
            cms.Items.Add(new ToolStripSeparator());
            cms.Items.Add(T("Expand All", "全部展开"), null, (s, e) => _tree.ExpandAll());
            cms.Items.Add(T("Collapse All", "全部折叠"), null, (s, e) => _tree.CollapseAll());

            // 2. ★★★ 新增：Opening 事件，根据选中节点的类型动态显示/隐藏菜单项 ★★★
            cms.Opening += (s, e) => 
            {
                var node = _tree.SelectedNode;
                if (node == null)
                {
                    e.Cancel = true; // 没选中东西就不显示菜单
                    return;
                }

                bool isSensor = node.Tag is ISensor;
                
                // 任何节点都可以复制名称
                itemCopyName.Visible = true;
                
                // 只有传感器才有 ID 和 Value
                itemCopyId.Visible = isSensor;
                itemCopyVal.Visible = isSensor;
            };

            _tree.ContextMenuStrip = cms;

            this.Controls.Add(_tree);
            this.Controls.Add(_headerPanel);
            this.Controls.Add(pnlToolbar);

            RebuildTree("");

            // 局部刷新定时器
            _refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _refreshTimer.Tick += (s, e) => UpdateVisibleNodesSmart();
            _refreshTimer.Start();
        }

        private void UpdateVisibleNodesSmart()
        {
            if (!this.Visible || _tree.IsDisposed) return;
            if (_waiting) { RebuildTree(_searchInput.Text.Trim()); return; }
            TreeNode node = _tree.TopNode;
            while (node != null)
            {
                if (node.Bounds.Top > _tree.ClientSize.Height) break;
                if (node.Tag is ISensor) _tree.InvalidateSensorValue(node);
                node = node.NextVisibleNode;
            }
        }

        private void HeaderPanel_Paint(object? sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            
            // 使用 ClientSize 确保不包含边框宽度
            int w = _tree.ClientSize.Width;

            // 1. 绘制底部分割线
            using (var pen = new Pen(Color.FromArgb(230, 230, 230)))
                g.DrawLine(pen, 0, _headerPanel.Height - 1, w, _headerPanel.Height - 1);

            var font = UIFonts.Bold(9);
            
            // --- 坐标计算 (从右向左推，基准必须与 LiteTreeView 完全一致) ---
            // 布局逻辑: [窗口右边] - [右边距] - [图标占位] - [间距] - [Max列] - [间距] - [Value列]
            
            int rightMargin = UIUtils.S(_tree.RightMargin);
            int iconWidth = UIUtils.S(_tree.IconWidth);
            int colMaxW = UIUtils.S(_tree.ColMaxWidth);
            int colValW = UIUtils.S(_tree.ColValueWidth);
            int gap = UIUtils.S(10); // 列之间的间距

            // 计算各列的 X 坐标 (Left)
            int xIconLeft = w - rightMargin - iconWidth;
            int xMaxLeft = w - rightMargin - UIUtils.S(25) - colMaxW;
            int xValueLeft = xMaxLeft - UIUtils.S(20) - colValW;

            // --- 绘制文本 ---
            // 关键修复：添加 SingleLine | EndEllipsis 防止文字乱码换行

            // 2. 绘制 "Sensor" (左侧)
            // 使用 Rectangle 而不是 Point，并垂直居中，防止位置跑偏
            Rectangle titleRect = new Rectangle(UIUtils.S(30), 0, Math.Max(1, xValueLeft - UIUtils.S(40)), _headerPanel.Height);
            TextRenderer.DrawText(g, " " + T("Sensor", "传感器"), font, titleRect, UIColors.TextSub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

            // 3. 绘制 "Max"
            Rectangle maxRect = new Rectangle(xMaxLeft, 0, colMaxW, _headerPanel.Height);
            TextRenderer.DrawText(g, T("Max", "峰值"), font, maxRect, Color.FromArgb(80, 80, 80),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);

            // 4. 绘制 "Value"
            Rectangle valRect = new Rectangle(xValueLeft, 0, colValW, _headerPanel.Height);
            TextRenderer.DrawText(g, T("Value", "数值"), font, valRect, Color.FromArgb(80, 80, 80), 
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
            
        }

        private void RebuildTree(string filter)
        {
            var monitor = HardwareMonitor.Instance;
            if (monitor == null || !Monitor.TryEnter(monitor.SyncLock)) { _waiting = true; return; }
            _tree.BeginUpdate();
            try
            {
                static IEnumerable<TreeNode> All(TreeNodeCollection nodes)
                {
                    foreach (TreeNode n in nodes)
                    {
                        yield return n;
                        foreach (var sub in All(n.Nodes)) yield return sub;
                    }
                }
                if (!_filtering && filter.Length != 0)
                {
                    _expanded.Clear();
                    foreach (var n in All(_tree.Nodes)) if (n.IsExpanded) _expanded.Add(n.FullPath);
                }
                _tree.Nodes.Clear();
                var hardware = monitor.ComputerInstance.Hardware;
                _waiting = hardware.Count == 0;
                if (_waiting) { _tree.Nodes.Add(T("Initializing...", "初始化中…")); return; }
                bool searching = filter.Length != 0;
                bool first = !searching && !_filtering;
                foreach (var hw in hardware)
                {
                    AddHardwareNode(_tree.Nodes, hw, filter, searching, first);
                    first = false;
                }
                if (_filtering && !searching)
                    foreach (var n in All(_tree.Nodes)) if (_expanded.Contains(n.FullPath)) n.Expand();
                _filtering = searching;
            }
            finally
            {
                _tree.EndUpdate();
                Monitor.Exit(monitor.SyncLock);
                _headerPanel.Invalidate();
            }
        }

        private void AddHardwareNode(TreeNodeCollection parentNodes, IHardware hw, string filter, bool isSearch, bool isFirstHardware)
        {
            string typeStr = GetHardwareTypeString(hw.HardwareType);
            // ★★★ 替换这里：使用强力白名单清洗 ★★★
            string cleanName = SanitizeHardwareName(hw.Name);
            string label = $"{typeStr} {cleanName}";

            var hwNode = new TreeNode(label) { Tag = hw };
            bool hasContent = false;

            var groups = hw.Sensors.GroupBy(s => s.SensorType).OrderBy(g => g.Key);
            foreach (var group in groups)
            {
                string typeName = GetSensorTypeString(group.Key);
                // ★★★ 修改：创建节点时，把 SensorType (group.Key) 存入 Tag ★★★
                var typeNode = new TreeNode(typeName) { Tag = group.Key };

                bool groupHasMatch = false;
                foreach (var s in group)
                {
                    if (isSearch && !s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !hw.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    typeNode.Nodes.Add(new TreeNode(s.Name) { Tag = s });
                    groupHasMatch = true;
                }

                if (groupHasMatch)
                {
                    hwNode.Nodes.Add(typeNode);
                    if (isSearch) typeNode.Expand(); // 只有搜索模式下才展开传感器类型分组
                    hasContent = true;
                }
            }

            foreach (var subHw in hw.SubHardware)
            {
                // 如果当前是第一个硬件节点，其子硬件也需要展开分组
                AddHardwareNode(hwNode.Nodes, subHw, filter, isSearch, isFirstHardware);
            }
            if (hwNode.Nodes.Count > 0) hasContent = true;

            if (!isSearch || hasContent || hw.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                parentNodes.Add(hwNode);
                
                // ★★★ 默认行为调整 ★★★
                if (isSearch)
                {
                    hwNode.Expand(); // 搜索时全展开
                }
                else
                {
                    if (isFirstHardware)
                    {
                        hwNode.Expand(); // 第一个硬件节点展开，显示所有传感器分组
                    }
                    // 其他硬件节点保持折叠
                }
            }
        }

        private void CopyInfo(string type)
        {
            var node = _tree.SelectedNode;
            if (node == null) return;

            string? text;
            var monitor = HardwareMonitor.Instance;
            if (monitor == null) return;
            lock (monitor.SyncLock)
            {
                text = node.Tag switch
                {
                    ISensor sensor when type == "Value" => sensor.Value?.ToString(),
                    ISensor sensor when type == "ID" => sensor.Identifier.ToString(),
                    ISensor sensor => sensor.Name,
                    IHardware hw => SanitizeHardwareName(hw.Name),
                    SensorType st => st.ToString(),
                    _ => node.Text
                };
            }
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.ExternalException ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _searchTimer.Dispose();
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
            base.OnFormClosed(e);
            this.Dispose();
        }

        private string GetHardwareTypeString(HardwareType type)
        {
            switch (type) {
                case HardwareType.Cpu: return T("CPU", "处理器");
                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel: return T("GPU", "显卡");
                case HardwareType.Memory: return T("Memory", "内存");
                case HardwareType.Motherboard: return T("Motherboard", "主板");
                case HardwareType.Storage: return T("Storage", "硬盘");
                case HardwareType.Network: return T("Network", "网卡");
                case HardwareType.SuperIO: return T("SuperIO", "IO芯片");
                // 可选：如果遇到水冷控制器等
                case HardwareType.Cooler: return T("Cooler", "散热器");
                default: return $"{type}";
            }
        }
        private string GetSensorTypeString(SensorType type)
        {
            switch (type) {
                case SensorType.Temperature: return T("Temperature", "温度");
                case SensorType.Load: return T("Load", "负载");
                case SensorType.Fan: return T("Fan", "风扇");
                case SensorType.Power: return T("Power", "功耗");
                case SensorType.Clock: return T("Clock", "频率");
                case SensorType.Control: return T("Control", "控制");
                case SensorType.Voltage: return T("Voltage", "电压");
                case SensorType.Data: return T("Data", "数据");
                case SensorType.SmallData: return T("SmallData", "小型数据");
                case SensorType.Throughput: return T("Throughput", "吞吐量");
                // ★★★ 新增以下三项 ★★★
                case SensorType.Level: return T("Level", "剩余/寿命"); // 用于 SSD 寿命或油箱液位
                case SensorType.Factor: return T("Factor", "系数");      // 用于写入放大系数等
                case SensorType.Timing: return T("Timing", "时序");
                default: return $"{type}";
            }
        }

        // 强力清洗：只保留看着像“正常名字”的字符
        private static string SanitizeHardwareName(string input) =>
            new string(input.Where(c => !char.IsControl(c)).ToArray()).Trim();
    }
}
