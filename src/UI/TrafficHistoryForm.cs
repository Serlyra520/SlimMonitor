using SlimMonitor.UI.Controls;
using System.Globalization;
using System.Reflection; // 用于给 DataGridView 开缓冲
using SlimMonitor.Core;

namespace SlimMonitor
{
    public enum HistoryViewMode { Daily, Weekly, Monthly, Quarterly, Yearly }

    public class TrafficHistoryForm : Form
    {
        private readonly Settings _cfg;
        private readonly System.Windows.Forms.Timer _timer;

        private Label _lblSessionUp = null!, _lblSessionDown = null!;
        private Label _lblTodayUp = null!, _lblTodayDown = null!;
        private Label _lblListSummary = null!;
        private DataGridView _grid = null!;
        private Dictionary<HistoryViewMode, Button> _viewButtons = new Dictionary<HistoryViewMode, Button>();

        private HistoryViewMode _currentMode = HistoryViewMode.Daily;

        private float _scale = 1.0f;

        private DateTime _shownDay = DateTime.Today;

        protected override void OnResizeBegin(EventArgs e)
        {
            this.SuspendLayout();
            base.OnResizeBegin(e);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            this.ResumeLayout(true);
        }

        // === 配色 ===
        private readonly Color C_Back = UIColors.MainBg;
        private readonly Color C_Panel = UIColors.CardBg;
        private readonly Color C_GridBack = UIColors.CardBg;
        private readonly Color C_GridLine = UIColors.Border;
        private readonly Color C_TextMain = UIColors.TextMain;
        private readonly Color C_TextDim = UIColors.TextSub;
        private readonly Color C_Header = UIColors.GroupHeader;

        private readonly Color C_Up = UIColors.Blue;
        private readonly Color C_Down = UIColors.Primary;
        private readonly Color C_BarBg = UIColors.NavHover;

        private readonly Color C_Highlight = UIColors.TextWarn;

        public TrafficHistoryForm(Settings cfg)
        {
            _cfg = cfg;
            // 【修改点 1】开启窗体自身的双缓冲（解决背景白屏）
            this.DoubleBuffered = true;

            _scale = DeviceDpi / 96f;
            Icon = Properties.Resources.AppIcon;

            this.Text = LanguageManager.T("Traffic.TrafficStatistics");
            this.Size = new Size(S(840), S(650));
            this.MinimumSize = new Size(S(840), S(650));
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = C_Back;
            this.ForeColor = C_TextMain;
            this.Font = UIFonts.Regular(9);

            // 【修改点 2】在 InitializeUI 前后加上挂起和恢复布局
            // 这会让系统知道：“我还没摆好控件，先别画，等我摆完了再一次性画出来”
            this.SuspendLayout(); 
            InitializeUI();
            this.ResumeLayout(true); // 参数 true 也就是立即执行布局逻辑

            SwitchView(HistoryViewMode.Daily);
            UpdateRealtimeStats();

            _timer = new System.Windows.Forms.Timer { Interval = 1000 };
            _timer.Tick += (_, __) => UpdateRealtimeStats();
            _timer.Start();
        }

        private int S(int pixel) => (int)Math.Round(pixel * _scale);

        private void InitializeUI()
        {
            // === 1. 顶部仪表盘 ===
            var pnlDash = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(120),
                BackColor = C_Panel,
            };

            var readings = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2,
                Padding = new Padding(S(18), S(18), S(18), S(12)) };
            readings.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            readings.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            Label Add(int index, string title, Color ink)
            {
                readings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
                readings.Controls.Add(new Label { Text = title, AutoEllipsis = true, Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleCenter, ForeColor = C_TextDim }, index, 0);
                var value = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, Font = UIFonts.Bold(15),
                    TextAlign = ContentAlignment.MiddleCenter, ForeColor = ink };
                readings.Controls.Add(value, index, 1);
                return value;
            }
            _lblSessionUp = Add(0, LanguageManager.T("Traffic.SessionUpload"), C_Up);
            _lblSessionDown = Add(1, LanguageManager.T("Traffic.SessionDownload"), C_Down);
            _lblTodayUp = Add(2, LanguageManager.T("Traffic.TodaySUpload"), C_Up);
            _lblTodayDown = Add(3, LanguageManager.T("Traffic.TodaySDownload"), C_Down);
            pnlDash.Controls.Add(readings);
            this.Controls.Add(pnlDash);

            // === 2. 视图切换栏 ===
            var pnlTool = new Panel { Dock = DockStyle.Top, Height = S(55), BackColor = C_Back };
            pnlTool.Controls.Add(new Label
            {
                Text = LanguageManager.T("Traffic.View"),
                ForeColor = C_TextDim,
                Location = new Point(S(20), S(18)),
                AutoSize = true,
                Font = UIFonts.Regular(9)
            });

            int btnX = S(140);
            _viewButtons.Add(HistoryViewMode.Daily, CreateBtn(pnlTool, LanguageManager.T("Traffic.Day"), ref btnX));
            _viewButtons.Add(HistoryViewMode.Weekly, CreateBtn(pnlTool, LanguageManager.T("Traffic.Week"), ref btnX));
            _viewButtons.Add(HistoryViewMode.Monthly, CreateBtn(pnlTool, LanguageManager.T("Traffic.Month"), ref btnX));
            _viewButtons.Add(HistoryViewMode.Quarterly, CreateBtn(pnlTool, LanguageManager.T("Traffic.Quarter"), ref btnX));
            _viewButtons.Add(HistoryViewMode.Yearly, CreateBtn(pnlTool, LanguageManager.T("Traffic.Year"), ref btnX));
            this.Controls.Add(pnlTool);

            // === 3. 底部汇总栏 ===
            var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = S(45), BackColor = C_Panel };
            _lblListSummary = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = C_TextMain,
                Font = UIFonts.Bold(10),
                Padding = new Padding(0, 0, S(25), 0),
                Text = "Loading..."
            };
            var export = new SlimButton(LanguageManager.T("Editor.ExportLog")) { Location = new Point(S(12), S(5)) };
            export.Click += (_, _) => ExportTraffic();
            var clear = new SlimButton(LanguageManager.T("Editor.ClearLog")) { Location = new Point(S(102), S(5)) };
            clear.Click += (_, _) =>
            {
                if (MessageBox.Show(this, LanguageManager.T("Editor.ClearTraffic"), Text, MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                TrafficLogger.ClearHistory();
                LoadGridData(_currentMode);
                UpdateRealtimeStats();
            };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, Padding = new Padding(S(9), S(2), 0, 0) };
            actions.Controls.AddRange([export, clear]);
            pnlBottom.Controls.AddRange([_lblListSummary, actions]);
            this.Controls.Add(pnlBottom);

            // === 4. 列表 ===
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = C_GridBack,
                BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false,
                GridColor = C_GridLine,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                RowHeadersVisible = false,
                AllowUserToAddRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                ColumnHeadersHeight = S(45),
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };

            _grid.ColumnHeadersDefaultCellStyle.BackColor = C_Header;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = C_TextDim;
            _grid.ColumnHeadersDefaultCellStyle.Font = UIFonts.Bold(10);
            _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;

            _grid.DefaultCellStyle.BackColor = C_GridBack;
            _grid.DefaultCellStyle.ForeColor = C_TextMain;
            _grid.DefaultCellStyle.SelectionBackColor = UIColors.NavSelected;
            _grid.DefaultCellStyle.SelectionForeColor = C_TextMain;
            _grid.DefaultCellStyle.Font = UIFonts.Regular(10);
            _grid.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            _grid.RowTemplate.Height = S(36);
            DpiChanged += (_, e) =>
            {
                _scale = e.DeviceDpiNew / 96f;
                _grid.ColumnHeadersHeight = pnlBottom.Height = S(45);
                _grid.RowTemplate.Height = S(36);
                pnlDash.Height = S(120);
                pnlTool.Height = S(55);
                LoadGridData(_currentMode);
                Invalidate(true);
            };

            // 添加列，并显式指定 SortMode 为 Automatic
            // Tag结构: [0]=Total, [1]=Max, [2]=Up, [3]=Down
            var colDate = new DataGridViewTextBoxColumn { Name = "Date", HeaderText = LanguageManager.T("Traffic.Period"), FillWeight = 90, SortMode = DataGridViewColumnSortMode.Automatic };
            colDate.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            _grid.Columns.Add(colDate);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Up", HeaderText = LanguageManager.T("Traffic.Up"), FillWeight = 80, SortMode = DataGridViewColumnSortMode.Automatic });
            _grid.Columns["Up"].DefaultCellStyle.ForeColor = C_Up;

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Down", HeaderText = LanguageManager.T("Traffic.Down"), FillWeight = 80, SortMode = DataGridViewColumnSortMode.Automatic });
            _grid.Columns["Down"].DefaultCellStyle.ForeColor = C_Down;

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Total", HeaderText = LanguageManager.T("Traffic.Total"), FillWeight = 80, SortMode = DataGridViewColumnSortMode.Automatic });

            _grid.Columns.Add(new DataGridViewImageColumn { Name = "Chart", HeaderText = LanguageManager.T("Traffic.Ratio"), FillWeight = 180, SortMode = DataGridViewColumnSortMode.Automatic });

            // 绘图事件
            _grid.CellPainting += Grid_CellPainting;

            // ★★★ 核心修复：自定义排序逻辑 ★★★
            _grid.SortCompare += Grid_SortCompare;

            this.Controls.Add(_grid);
            _grid.BringToFront();
        }

        // ★★★ 新增：自定义排序方法 ★★★
        private void Grid_SortCompare(object? sender, DataGridViewSortCompareEventArgs e)
        {
            // 1. 获取两行的 Tag 数据 (long数组)
            // Tag: [0]=Total, [1]=Max, [2]=Up, [3]=Down
            var tag1 = _grid.Rows[e.RowIndex1].Tag as long[];
            var tag2 = _grid.Rows[e.RowIndex2].Tag as long[];

            if (tag1 == null || tag2 == null)
            {
                e.Handled = false;
                return;
            }

            long val1 = 0, val2 = 0;

            // 2. 根据点击的列名，决定比较哪个数值
            switch (e.Column.Name)
            {
                case "Up":
                    val1 = tag1[2]; val2 = tag2[2];
                    break;
                case "Down":
                    val1 = tag1[3]; val2 = tag2[3];
                    break;
                case "Total":
                case "Chart": // 点击图表列也按总流量排序
                    val1 = tag1[0]; val2 = tag2[0];
                    break;
                default:
                    // 对于 "Date" 列，直接使用默认的字符串排序即可 (yyyy-MM-dd 本身就是可排序的)
                    // 如果您希望周报/季报也完美排序，建议保持默认字符序，通常也是对的
                    e.Handled = false;
                    return;
            }

            // 3. 执行数字比较
            e.SortResult = val1.CompareTo(val2);
            e.Handled = true; // 告诉系统：我排完了，你别管了
        }

        private void ExportTraffic()
        {
            using var dialog = new SaveFileDialog { FileName = $"Traffic-{DateTime.Today:yyyy-MM-dd}.csv", Filter = "CSV (*.csv)|*.csv" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var rows = AggregateData(TrafficLogger.Snapshot(), _currentMode);
                AtomicFile.Write(dialog.FileName, tmp => File.WriteAllLines(tmp, rows.Select(row => $"{row.DateLabel},{row.Upload},{row.Download},{row.Total}")
                    .Prepend(LanguageManager.T("Traffic.ExportHeader")), new System.Text.UTF8Encoding(true)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private Button CreateBtn(Panel p, string txt, ref int x)
        {
            var btn = new SlimButton(txt)
            {
                Text = txt,
                Location = new Point(x, S(12)),
                Size = new Size(S(100), S(30)),
                FlatStyle = FlatStyle.Flat,
                BackColor = C_Back,
                ForeColor = C_TextDim,
                Cursor = Cursors.Hand,
                Font = UIFonts.Regular(9)
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (s, e) => SwitchView(_viewButtons.FirstOrDefault(kv => kv.Value == s).Key);
            p.Controls.Add(btn);
            x += S(105);
            return btn;
        }

        private void UpdateRealtimeStats()
        {
            if (_shownDay != DateTime.Today)
            {
                _shownDay = DateTime.Today;
                LoadGridData(_currentMode);
            }
            _lblSessionUp.Text = MetricUtils.FormatDataSize(_cfg.SessionUploadBytes);
            _lblSessionDown.Text = MetricUtils.FormatDataSize(_cfg.SessionDownloadBytes);
            var today = TrafficLogger.GetTodayStats();
            _lblTodayUp.Text = MetricUtils.FormatDataSize(today.up);
            _lblTodayDown.Text = MetricUtils.FormatDataSize(today.down);
        }

        private void SwitchView(HistoryViewMode mode)
        {
            _currentMode = mode;
            foreach (var kv in _viewButtons)
            {
                bool active = kv.Key == mode;
                kv.Value.BackColor = active ? UIColors.NavSelected : C_Back;
                kv.Value.ForeColor = active ? UIColors.Primary : C_TextDim;
            }
            LoadGridData(mode);
        }

        private void LoadGridData(HistoryViewMode mode)
        {
            _grid.Rows.Clear();
            var raw = TrafficLogger.Snapshot();
            if (raw == null || raw.Count == 0)
            {
                _lblListSummary.Text = LanguageManager.T("Traffic.NoData");
                return;
            }

            var list = AggregateData(raw, mode);
            if (list.Count == 0) { _lblListSummary.Text = LanguageManager.T("Traffic.NoData"); return; }
            long maxTotal = list.Max(x => x.Total);
            if (maxTotal == 0) maxTotal = 1;

            double avg = list.Average(x => x.Total);
            double threshold = Math.Max(avg * 2.0, 1024.0 * 1024 * 1024);

            long sumUp = 0, sumDown = 0;
            foreach (var item in list)
            {
                int idx = _grid.Rows.Add();
                var row = _grid.Rows[idx];

                bool isOutlier = item.Total > threshold;
                string dateText = item.DateLabel;

                row.Cells["Date"].Value = dateText;
                row.Cells["Up"].Value = MetricUtils.FormatDataSize(item.Upload);
                row.Cells["Down"].Value = MetricUtils.FormatDataSize(item.Download);



                row.Cells["Total"].Value = MetricUtils.FormatDataSize(item.Total);

                if (isOutlier)
                {
                    row.DefaultCellStyle.ForeColor = C_Highlight;
                    row.Cells["Up"].Style.ForeColor = C_Up;
                    row.Cells["Down"].Style.ForeColor = C_Down;
                }

                // 存入数值供排序和绘图使用
                row.Tag = new long[] { item.Total, maxTotal, item.Upload, item.Download };

                sumUp += item.Upload;
                sumDown += item.Download;
            }

            _grid.ClearSelection();
            _lblListSummary.Text = $"{LanguageManager.T("Traffic.Total")}   {MetricUtils.FormatDataSize(sumUp + sumDown)}      ↑ {MetricUtils.FormatDataSize(sumUp)}      ↓ {MetricUtils.FormatDataSize(sumDown)}";
        }

        private void Grid_CellPainting(object? sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex >= 0 && e.RowIndex >= 0 && _grid.Columns[e.ColumnIndex].Name == "Chart")
            {
                e.Paint(e.CellBounds, DataGridViewPaintParts.All & ~DataGridViewPaintParts.ContentForeground);
                var row = _grid.Rows[e.RowIndex];
                if (row.Tag is long[] stats)
                {
                    long total = stats[0], max = stats[1], up = stats[2];
                    if (max > 0 && e.Graphics != null)
                    {
                        Rectangle r = e.CellBounds;
                        r.Inflate(-S(14), -(r.Height - S(7)) / 2);
                        e.Graphics.FillRectangle(UIUtils.GetBrush(C_BarBg), r);

                        float pctTotal = Math.Clamp((float)total / Math.Max(1, max), 0, 1);

                        int wTotal = (int)(r.Width * pctTotal);
                        if (wTotal < 4 && pctTotal > 0) wTotal = 4;

                        if (wTotal > 0)
                        {
                            float pctUp = total > 0 ? (float)up / total : 0;
                            int wUp = (int)(wTotal * pctUp);
                            int wDown = wTotal - wUp;
                            var upload = UIUtils.GetBrush(C_Up);
                            var download = UIUtils.GetBrush(C_Down);
                            if (wUp > 0) e.Graphics.FillRectangle(upload, new Rectangle(r.X, r.Y, wUp, r.Height));
                            if (wDown > 0) e.Graphics.FillRectangle(download, new Rectangle(r.X + wUp, r.Y, wDown, r.Height));
                        }
                    }
                }
                e.Handled = true;
            }
        }

        private List<DisplayItem> AggregateData(Dictionary<string, DailyRecord> raw, HistoryViewMode mode)
        {
            var source = raw.Select(x => { DateTime.TryParseExact(x.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d); return new { D = d, V = x.Value }; }).Where(x => x.D != DateTime.MinValue).ToList();
            return source.GroupBy(x => GetKey(x.D, mode))
                .Select(g => new DisplayItem
                {
                    DateLabel = g.Key,
                    SortDate = g.Max(x => x.D),
                    Upload = g.Sum(x => x.V.Upload),
                    Download = g.Sum(x => x.V.Download)
                })
                .OrderByDescending(x => x.SortDate).ToList();
        }

        internal static string GetKey(DateTime d, HistoryViewMode m) => m switch
        {
            HistoryViewMode.Daily => d.ToString("yyyy-MM-dd"),
            HistoryViewMode.Weekly => $"{ISOWeek.GetYear(d)}-W{ISOWeek.GetWeekOfYear(d):00}",
            HistoryViewMode.Monthly => d.ToString("yyyy-MM"),
            HistoryViewMode.Quarterly => $"{d.Year}-Q{(d.Month - 1) / 3 + 1}",
            HistoryViewMode.Yearly => d.ToString("yyyy"),
            _ => d.ToString("yyyy-MM-dd")
        };

        private class DisplayItem { public string DateLabel = ""; public DateTime SortDate; public long Upload; public long Download; public long Total => Upload + Download; }

        protected override void OnFormClosed(FormClosedEventArgs e) 
        { 
            _timer.Stop(); 
            _timer.Dispose();
            base.OnFormClosed(e); 
        }

        // 确保窗口在显示时居中
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 强制窗口居中
            this.StartPosition = FormStartPosition.CenterScreen;
            this.CenterToScreen();
        }
    }
}
