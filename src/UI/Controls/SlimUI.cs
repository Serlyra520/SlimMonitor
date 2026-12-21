using System;
using System.Drawing;
using System.Windows.Forms;
using SlimMonitor.Core; // 确保引用了 UIUtils
using SlimMonitor.UI.SettingsPage;

namespace SlimMonitor.UI.Controls
{
    public static class UIColors
    {
        public static readonly Color MainBg = Color.FromArgb(244, 247, 250);
        public static readonly Color SidebarBg = Color.FromArgb(237, 244, 246);
        public static readonly Color CardBg = Color.White;
        public static readonly Color Border = Color.FromArgb(219, 227, 232);
        public static readonly Color Primary = Color.FromArgb(0, 125, 121);
        public static readonly Color TextMain = Color.FromArgb(24, 35, 48);
        public static readonly Color TextSub = Color.FromArgb(58, 76, 90);
        public static readonly Color GroupHeader = Color.FromArgb(239, 245, 247);
        public static readonly Color NavSelected = Color.FromArgb(208, 239, 235);
        public static readonly Color NavHover = Color.FromArgb(227, 237, 240);
        public static readonly Color TextWarn = Color.FromArgb(157, 92, 7);
        public static readonly Color TextCrit = Color.FromArgb(183, 52, 49);
        public static readonly Color Blue = Color.FromArgb(49, 101, 191);

        public static void Round(Graphics g, Rectangle rect, int radius, Color fill, Color? line = null)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = UIUtils.RoundRect(rect, radius);
            g.FillPath(UIUtils.GetBrush(fill), path);
            if (line.HasValue)
            {
                g.DrawPath(UIUtils.GetPen(line.Value), path);
            }
        }
    }

    internal class BrandMark : Control
    {
        public BrandMark() { DoubleBuffered = true; TabStop = false; }
        protected override void OnPaint(PaintEventArgs e)
        {
            using var icon = new Icon(Properties.Resources.AppIcon, Size);
            e.Graphics.DrawIcon(icon, ClientRectangle);
        }
    }

    public class SlimActionRow : Panel
    {
        public Label Label { get; private set; }
        public Control RightControl { get; private set; }

        public SlimActionRow(string title, Control rightControl)
        {
            this.Height = UIUtils.S(40);
            this.Margin = new Padding(0); // Full width item
            this.Padding = new Padding(0);

            Label = new Label {
                Text = title,
                AutoEllipsis = true,
                Font = UIFonts.Regular(9),
                ForeColor = UIColors.TextSub, // Slightly gray for descriptions/tips
                TextAlign = ContentAlignment.MiddleLeft 
            };

            RightControl = rightControl;
            
            this.Controls.Add(RightControl);
            this.Controls.Add(Label);

            this.Layout += (s, e) => {
                int mid = this.Height / 2;

                
                // Position RightControl on the right
                if (RightControl.Dock != DockStyle.Fill && RightControl.Dock != DockStyle.Top && RightControl.Dock != DockStyle.Bottom)
                {
                    RightControl.Location = new Point(Width - RightControl.Width - UIUtils.S(5), mid - RightControl.Height / 2);
                    Label.Bounds = new Rectangle(0, 0, Math.Max(0, RightControl.Left - UIUtils.S(6)), Height);
                }
            };
        }
    }

    public class SlimThresholdRow : Panel
    {
        public SlimThresholdRow(SettingsPageBase page, string title, string unit, ValueRange range)
        {
            this.Height = UIUtils.S(40);
            this.Margin = new Padding(0);
            this.Padding = new Padding(0);

            // Title
            var lblTitle = new Label {
                Text = title, AutoEllipsis = true,
                Font = UIFonts.Regular(9), ForeColor = UIColors.TextMain,
                TextAlign = ContentAlignment.MiddleLeft
            };
            this.Controls.Add(lblTitle);

            // Right Container
            var rightBox = new FlowLayoutPanel {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight, WrapContents = false, 
                BackColor = Color.Transparent, Padding = new Padding(0)
            };

            // Inputs
            var inputWarn = new SlimNumberInput(range.Warn.ToString(), unit, LanguageManager.T("Menu.ValueWarnColor"), 140, UIColors.TextWarn);
            inputWarn.Padding = UIUtils.S(new Padding(0, 5, 0, 1));
            
            var arrow = new Label { Text = "➜", AutoSize = true, ForeColor = Color.LightGray, Font = UIFonts.Regular(9), Margin = UIUtils.S(new Padding(5, 4, 5, 0)) };
            
            var inputCrit = new SlimNumberInput(range.Crit.ToString(), unit, LanguageManager.T("Menu.ValueCritColor"), 140, UIColors.TextCrit);
            inputCrit.Padding = UIUtils.S(new Padding(0, 5, 0, 1));

            // Immediate Binding
            inputWarn.Inner.TextChanged += (s, e) => range.Warn = inputWarn.ValueDouble;
            inputCrit.Inner.TextChanged += (s, e) => range.Crit = inputCrit.ValueDouble;

            page.RegisterRefresh(() => {
                inputWarn.Inner.Text = range.Warn.ToString();
                inputCrit.Inner.Text = range.Crit.ToString();
            });

            rightBox.Controls.Add(inputWarn);
            rightBox.Controls.Add(arrow);
            rightBox.Controls.Add(inputCrit);
            this.Controls.Add(rightBox);

            // Layout
            this.Layout += (s, e) => {

                rightBox.Location = new Point(Width - rightBox.Width - UIUtils.S(5), (Height - rightBox.Height) / 2);
                lblTitle.Bounds = new Rectangle(UIUtils.S(5), 0, Math.Max(0, rightBox.Left - UIUtils.S(10)), Height);
            };
            
            // Separator Line
            this.Paint += (s, e) => {
                using(var p = new Pen(Color.FromArgb(240, 240, 240))) e.Graphics.DrawLine(p, 0, Height-1, Width, Height-1);
            };
        }
    }

    public class SlimHintRow : Panel
    {
        public SlimHintRow(string text, int indent = 0)
        {
            this.Dock = DockStyle.Top;
            this.Margin = new Padding(0);
            this.Padding = UIUtils.S(new Padding(indent, 5, 5, 5));
            this.AutoSize = true;

            var lbl = new Label { 
                Text = text, 
                AutoSize = true, 
                MaximumSize = new Size(UIUtils.S(500), 0), // Limit width to trigger wrap? Actual width set in Layout
                Font = UIFonts.Regular(9),
                ForeColor = Color.Gray,
                Dock = DockStyle.Fill
            };
            this.Controls.Add(lbl);
            
            // Dynamic Height based on text
            this.Resize += (s, e) => {
                lbl.MaximumSize = new Size(this.Width - this.Padding.Horizontal, 0);
            };
        }
    }

    public class SlimSettingsGroup : Panel
    {
        private TableLayoutPanel _layout;
        private Panel _header; // ★★★ 提升为成员变量
        private int _colTracker = 0;

        public SlimSettingsGroup(string title)
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            DoubleBuffered = true;
            Padding = UIUtils.S(new Padding(13, 5, 13, 10));
            BackColor = UIColors.MainBg;
            var inner = new Panel { Dock = DockStyle.Top, BackColor = Color.White, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            _header = new Panel { Dock = DockStyle.Top, Height = UIUtils.S(43), BackColor = Color.White };
            _header.Controls.Add(new Label {
                Text = title, Location = new Point(UIUtils.S(7), UIUtils.S(13)), AutoSize = true,
                Font = UIFonts.Bold(10), ForeColor = UIColors.TextMain
            });
            Paint += (_, e) => UIColors.Round(e.Graphics, new Rectangle(0, 0, Width-1, Height-1),
                UIUtils.S(13), Color.White, UIColors.Border);

            _layout = new TableLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1,
                // ★★★ 修改：Padding 缩放
                Padding = UIUtils.S(new Padding(8, 0, 8, 3)), BackColor = Color.White
            };
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _layout.SuspendLayout();
            inner.Controls.Add(_layout);
            inner.Controls.Add(_header);
            this.Controls.Add(inner);
        }

        internal void FinishLayout() => _layout.ResumeLayout(true);

        public void ShowFields(bool show) => _layout.Visible = show;

        public void CollapseInitially(Action? onExpand = null)
        {
            var title = _header.Controls[0];
            var button = new SlimButton(LanguageManager.T("Editor.Expand")) { Height = UIUtils.S(30) };
            button.Width = Math.Max(button.Width, TextRenderer.MeasureText(LanguageManager.T("Editor.Collapse"), button.Font).Width + UIUtils.S(22));
            bool open = false;
            ShowFields(false);
            void Toggle(object? sender, EventArgs e)
            {
                open = !open;
                ShowFields(open);
                button.Text = LanguageManager.T(open ? "Editor.Collapse" : "Editor.Expand");
                button.AccessibleName = title.Text + " " + button.Text;
                if (open) onExpand?.Invoke();
            }
            button.AccessibleName = title.Text + " " + button.Text;
            _header.Cursor = Cursors.Hand;
            title.Click += Toggle;
            _header.Click += Toggle;
            button.Click += Toggle;
            AddHeaderAction(button);
        }

        public void AddHeaderAction(Control action)
        {
            // 创建一个包装容器来控制垂直位置和边距
            var wrapper = new Panel 
            { 
                Dock = DockStyle.Right, 
                Width = action.Width + UIUtils.S(10), // 额外间距
                Padding = new Padding(0)
            };
            
            // 手动垂直居中 (Gap on Left)
            action.Location = new Point(UIUtils.S(10), (_header.Height - action.Height) / 2);
            
            wrapper.Controls.Add(action);
            _header.Controls.Add(wrapper);
            
            wrapper.BringToFront(); // 确保在最右侧
        }

        public void AddItem(Control item)
        {
            _layout.Controls.Add(item);
            item.Dock = DockStyle.Fill;
            // ★★★ 修改：Margin 缩放
            if (_colTracker == 0) { item.Margin = UIUtils.S(new Padding(0, 1, 20, 1)); _colTracker = 1; }
            else { item.Margin = UIUtils.S(new Padding(20, 1, 0, 1)); _colTracker = 0; }
        }

        public void AddFullItem(Control item)
        {
            _layout.Controls.Add(item);
            _layout.SetColumnSpan(item, 2);
            item.Dock = DockStyle.Fill;
            item.Margin = new Padding(0, 0, 0, 0); 
            _colTracker = 0; 
        }
    }

    public class SlimSettingsItem : Panel
    {
        public Label Label { get; private set; }

        public SlimSettingsItem(string text, Control ctrl)
        {
            Height = UIUtils.S(42);
            ctrl.AccessibleName = text;
            if (ctrl is SlimComboBox combo) combo.Inner.AccessibleName = text;
            if (ctrl is SlimUnderlineInput field) field.Inner.AccessibleName = text;
            Label = new Label {
                Text = text, AutoEllipsis = true, Font = UIFonts.Emphasis(text),
                ForeColor = UIColors.TextSub, TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(Label);
            Controls.Add(ctrl);
            Layout += (_, _) =>
            {
                ctrl.Location = new Point(Width - ctrl.Width, (Height - ctrl.Height) / 2);
                Label.Bounds = new Rectangle(0, 0, Math.Max(0, ctrl.Left - UIUtils.S(6)), Height);
            };
        }
    }

    // =======================================================================
    // 2. 交互组件
    // =======================================================================

    // ★★★ [优化版] 下划线输入框：支持前置标签 ★★★
    public class SlimUnderlineInput : Panel
    {
        public TextBox Inner;
        private Label? _lblUnit;   // 单位 (右侧)
        private Label? _lblLabel;  // 标签 (左侧)

        public SlimUnderlineInput(string text, string unit = "", string labelPrefix = "", int width = 160, Color? fontColor = null, HorizontalAlignment align = HorizontalAlignment.Left)
        {
            // ★★★ 修改：Size/Padding 缩放
            this.Size = new Size(UIUtils.S(width), UIUtils.S(26)); 
            this.BackColor = Color.Transparent;
            this.Padding = UIUtils.S(new Padding(0, 2, 0, 3)); 
            this.Cursor = Cursors.IBeam;

            // 1. 创建并添加输入框 (垫底)
            Inner = new TextBox {
                Text = text,
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Font = UIFonts.Emphasis(text),
                ForeColor = fontColor ?? UIColors.TextSub,
                TextAlign = align 
            };
            // this.Controls.Add(Inner); // Moved to end to ensure correct Dock order (Inner should be last Docked => Front of Z-Order)

            // 2. 添加单位 (Dock Right, 浮在右边)
            if (!string.IsNullOrEmpty(unit))
            {
                _lblUnit = new Label {
                    Text = unit,
                    AutoSize = true, 
                    Dock = DockStyle.Right,
                    Font = UIFonts.Regular(9),
                    ForeColor = Color.Gray, 
                    TextAlign = ContentAlignment.BottomRight, 
                    Padding = UIUtils.S(new Padding(0, 0, 0, 4))
                };
                this.Controls.Add(_lblUnit); 
                _lblUnit.Click += (s, e) => Inner.Focus();
            }

            // 3. 添加前置标签 (Dock Left, 浮在左边)
            if (!string.IsNullOrEmpty(labelPrefix))
            {
                _lblLabel = new Label {
                    Text = labelPrefix, 
                    AutoSize = true, 
                    Dock = DockStyle.Left,
                    Font = UIFonts.Regular(9),
                    ForeColor = fontColor ?? UIColors.TextSub,
                    TextAlign = ContentAlignment.BottomLeft, 
                    Padding = UIUtils.S(new Padding(0, 0, 4, 3))
                };
                this.Controls.Add(_lblLabel); 
                _lblLabel.Click += (s, e) => Inner.Focus();
            }

            // Add Inner last so it is at the Front of Z-Order (Index 0),
            // which means it is docked LAST (filling remaining space).
            this.Controls.Add(Inner);

            // 事件转发
            Inner.Enter += (s, e) => this.Invalidate();
            Inner.Leave += (s, e) => this.Invalidate();
            this.Click += (s, e) => Inner.Focus();

            // ★★★ Fix: Ensure Inner is at the top of Z-Order so it docks LAST (filling remaining space)
            // ensuring it respects the space taken by previously docked controls (Unit/Label)
            Inner.BringToFront(); 
        }

        
        protected override void OnPaint(PaintEventArgs e) {
            var c = Inner.Focused ? UIColors.Primary : Color.LightGray; 
            int h = Inner.Focused ? 2 : 1;

            // 画线逻辑：如果有左侧标签，线条从标签右侧开始画
            int startX = 0;
            if (_lblLabel != null) startX = _lblLabel.Width; 
            int drawWidth = this.Width - startX;

            // 线条画在底部 (Height - h)
            using (var b = new SolidBrush(c)) 
                e.Graphics.FillRectangle(b, startX, Height - h, drawWidth, h);
        }
    }

    // =======================================================================
    // 新增：专门的数字输入框 (继承自下划线输入框)
    // =======================================================================
    public class SlimNumberInput : SlimUnderlineInput
    {
        public SlimNumberInput(
            string text, 
            string unit = "", 
            string label = "",      
            int width = 160, 
            Color? color = null,    
            int maxLength = 10, bool allowEmpty = false)
            : base(text, unit, label, width, color, HorizontalAlignment.Center) 
        {
            this.Inner.MaxLength = maxLength;

            string previous = text;
            Inner.TextChanged += (_, _) =>
            {
                string input = Inner.Text;
                if (input is "" or "-" or "." or "," || TryNumber(input, out _)) { previous = input; return; }
                int caret = Math.Min(previous.Length, Inner.SelectionStart);
                Inner.Text = previous;
                Inner.SelectionStart = caret;
            };
            Inner.Leave += (_, _) =>
            {
                if (!TryNumber(Inner.Text, out _)) Inner.Text = allowEmpty ? "" : "0";
            };
        }

        internal static bool TryNumber(string text, out double value) =>
            double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint |
                System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture,
                out value) && double.IsFinite(value);

        public double ValueDouble => TryNumber(Inner.Text, out double v) ? v : 0;
    }

    public class SlimColorInput : Panel
    {
        public SlimUnderlineInput Input;
        public SlimColorPicker Picker;
        public string HexValue { get => Input.Inner.Text; set { Input.Inner.Text = value; Picker.SetHex(value); } }

        public SlimColorInput(string initialHex)
        {
            // ★★★ 修改：Size/Location 缩放
            this.Size = new Size(UIUtils.S(95), UIUtils.S(26)); 
            Picker = new SlimColorPicker(initialHex) { Size = new Size(UIUtils.S(26), UIUtils.S(22)), Location = new Point(this.Width - UIUtils.S(26), UIUtils.S(3)) };
            
            // 适配新构造函数
            Input = new SlimUnderlineInput(initialHex, "", "", 60) { Location = new Point(0, 0) };
            
            Picker.ColorChanged += (s, e) => Input.Inner.Text = $"#{Picker.Value.R:X2}{Picker.Value.G:X2}{Picker.Value.B:X2}";
            Input.Inner.TextChanged += (s, e) => Picker.SetHex(Input.Inner.Text);
            this.Controls.Add(Input);
            this.Controls.Add(Picker);
        }
    }

    public class SlimColorPicker : Control
    {
        private Color _color;
        public event EventHandler? ColorChanged;
        public Color Value { get => _color; set { _color = value; Invalidate(); } }
        // ★★★ 修改：Size 缩放
        public SlimColorPicker(string initialHex) { SetHex(initialHex); this.Size = new Size(UIUtils.S(24), UIUtils.S(24)); this.Cursor = Cursors.Hand; this.DoubleBuffered = true; this.Click += (s, e) => PickColor(); }
        public void SetHex(string hex)
        {
            if (hex.Length != 7 || !hex.StartsWith('#') || hex.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") >= 0) return;
            _color = ThemeManager.ParseColor(hex);
            Invalidate();
        }
        private void PickColor() { using (var cd = new ColorDialog()) { cd.Color = _color; cd.FullOpen = true; if (cd.ShowDialog() == DialogResult.OK) { _color = cd.Color; ColorChanged?.Invoke(this, EventArgs.Empty); Invalidate(); } } }
        protected override void OnPaint(PaintEventArgs e) { using (var b = new SolidBrush(_color)) e.Graphics.FillRectangle(b, 0, 0, Width - 1, Height - 1); using (var p = new Pen(Color.Gray)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }
    }

    // 其他原有组件
    public class SlimComboItem
    { 
        public string Text { get; set; } = "";
        public string Value { get; set; } = "";
        public override string ToString() => Text;
    }

    public class NoScrollComboBox : ComboBox
    {
        protected override void WndProc(ref Message m)
        {
            // WM_MOUSEWHEEL = 0x020A
            if (m.Msg == 0x020A && !this.DroppedDown) return;
            base.WndProc(ref m);
        }
    }

    internal sealed class EditorField : Panel
    {
        public EditorField(Control input, int width)
        {
            DoubleBuffered = true;
            Size = UIUtils.S(new Size(width, 29));
            BackColor = Color.White;
            if (input is TextBox text) text.BorderStyle = BorderStyle.None;
            if (input is NumericUpDown number) number.BorderStyle = BorderStyle.None;
            input.ForeColor = UIColors.TextMain;
            input.BackColor = Color.White;
            input.Font = input is NumericUpDown ? UIFonts.For("0") : UIFonts.Regular(9);
            Controls.Add(input);
            input.Enter += (_, _) => Invalidate();
            input.Leave += (_, _) => Invalidate();
            Layout += (_, _) =>
            {
                int pad = UIUtils.S(6);
                input.Width = Math.Max(1, Width - 2 * pad);
                input.Location = new Point(pad, (Height - input.Height) / 2);
            };
            PerformLayout();
        }
        protected override void OnPaint(PaintEventArgs e) => UIColors.Round(e.Graphics,
            new Rectangle(0, 0, Width - 1, Height - 1), UIUtils.S(7), Color.White,
            ContainsFocus ? UIColors.Primary : UIColors.Border);
    }

    public class SlimComboBox : Panel
    { 
        public ComboBox Inner; 
        
        public SlimComboBox()
        { 
            this.Size = UIUtils.S(new Size(130, 30));
            this.BackColor = Color.White; 
            this.Padding = new Padding(1); 
            
            Inner = new NoScrollComboBox 
            {
                DisplayMember = "Text", ValueMember = "Value",
                DropDownStyle = ComboBoxStyle.DropDownList, 
                FlatStyle = FlatStyle.Flat, 
                ForeColor = UIColors.TextSub, 
                Font = UIFonts.Regular(9),
                // ★★★ 核心修复：移除 Dock.Fill，改为 None，以便我们可以手动居中它
                Dock = DockStyle.None, 
                BackColor = Color.White, 
                Margin = new Padding(0) 
            }; 
            this.Controls.Add(Inner); 

            // ★★★ 新增：手动布局以实现垂直居中 ★★★
            this.Layout += (s, e) => {
                int pad = UIUtils.S(6);
                Inner.SetBounds(pad, (Height - Inner.Height) / 2, Math.Max(1, Width - pad * 2), Inner.Height);
            };
            Inner.Enter += (_, _) => Invalidate();
            Inner.Leave += (_, _) => Invalidate();
            Paint += (_, e) => UIColors.Round(e.Graphics, new Rectangle(0, 0, Width-1, Height-1),
                UIUtils.S(7), Color.White, Inner.Focused ? UIColors.Primary : UIColors.Border);
        }

        public object? SelectedItem { get => Inner.SelectedItem; set => Inner.SelectedItem = value; }
        public int SelectedIndex { get => Inner.SelectedIndex; set => Inner.SelectedIndex = value; } 
        public ComboBox.ObjectCollection Items => Inner.Items; 
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string Text { get => Inner.Text; set => Inner.Text = value; } 

        // Helper methods for Key-Value pairs
        public void AddItem(string text, string value)
        {
             Inner.Items.Add(new SlimComboItem { Text = text, Value = value });

        }
        
        public bool SelectValue(string value)
        {
             for(int i=0; i<Inner.Items.Count; i++)
             {
                 if (Inner.Items[i] is SlimComboItem item && item.Value == value)
                 {
                     Inner.SelectedIndex = i;
                     return true;
                 }
             }
             for(int i=0; i<Inner.Items.Count; i++)
             {
                 if (Inner.Items[i] is SlimComboItem item &&
                     string.Equals(item.Text, value, StringComparison.OrdinalIgnoreCase))
                 {
                     Inner.SelectedIndex = i;
                     return true;
                 }
             }
             if (!string.IsNullOrWhiteSpace(value))
             {
                 string label = $"{value} ({LanguageManager.T("Details.NotAvailable")})";
                 AddItem(label, value);
                 Inner.SelectedIndex = Inner.Items.Count - 1;
             }
             else if (Inner.Items.Count > 0) Inner.SelectedIndex = 0;
             return false;
        }

        public string SelectedValue 
        {
            get => (Inner.SelectedItem as SlimComboItem)?.Value ?? "";
        }
    }
    public class SlimLink : Label
    {
        private Color _normalColor = UIColors.Primary;
        private Color _hoverColor = Color.FromArgb(0, 100, 200);

        public SlimLink(string text, Action? onClick = null)
        {
            this.Text = text;
            this.AutoSize = true;
            this.Cursor = Cursors.Hand;
            this.ForeColor = _normalColor;
            this.Font = UIFonts.For(text, 9, FontStyle.Underline);
            
            if (onClick != null)
                this.Click += (s, e) => { if (this.Enabled) onClick(); };

            this.MouseEnter += (s, e) => { if (this.Enabled) this.ForeColor = _hoverColor; };
            this.MouseLeave += (s, e) => { if (this.Enabled) this.ForeColor = _normalColor; };
        }

        public void SetColor(Color normal, Color hover)
        {
            _normalColor = normal;
            _hoverColor = hover;
            if (Enabled) this.ForeColor = normal;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            ForeColor = Enabled ? _normalColor : Color.Gray;
        }
    }

    // =======================================================================
    // 3. 组合/高级组件 (New Standard Components)
    // =======================================================================


    // 开关始终只绘制轨道和滑块，说明文字交给独立的 Label。
    public sealed class SlimCheck : CheckBox
    {
        public SlimCheck(bool value)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            AutoSize = false;
            Size = UIUtils.S(new Size(36, 24));
            Checked = value;
            Cursor = Cursors.Hand;
        }

        public Control WithCaption(string caption)
        {
            AccessibleName = caption;
            Margin = Padding.Empty;
            var row = new FlowLayoutPanel {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, Margin = Padding.Empty
            };
            var label = new Label {
                Text = caption, Font = UIFonts.Emphasis(caption), AutoSize = true,
                Anchor = AnchorStyles.Left, ForeColor = UIColors.TextSub,
                Margin = new Padding(UIUtils.S(4), 0, 0, 0), Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            label.Click += (_, _) => { if (Enabled) { Focus(); OnClick(EventArgs.Empty); } };
            row.Controls.AddRange([this, label]);
            return row;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            DrawTrack(g, ClientRectangle, Checked, Enabled);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }

        internal static void DrawTrack(Graphics g, Rectangle bounds, bool? value, bool enabled)
        {
            int h = bounds.Height * 3 / 4, w = bounds.Width - 3, pad = Math.Max(2, h / 9);
            int x = bounds.X + 1, y = bounds.Y + (bounds.Height - h) / 2;
            var fill = !enabled ? UIColors.Border : value switch
            { true => UIColors.Primary, null => Color.FromArgb(81, 150, 147), false => Color.FromArgb(153, 170, 182) };
            UIColors.Round(g, new Rectangle(x, y, w, h), h / 2, fill);
            int offset = value switch { true => w - h, null => (w - h) / 2, false => 0 };
            g.FillEllipse(Brushes.White, x + pad + offset, y + pad, h - 2 * pad, h - 2 * pad);
            if (!value.HasValue)
                g.FillRectangle(UIUtils.GetBrush(UIColors.Primary), x + w / 2 - h / 5, y + h / 2 - 1, 2 * (h / 5), 2);
        }
    }

    internal static class SlimNamePrompt
    {
        internal static string? Ask(IWin32Window owner, string title, string initial = "")
        {
            using var prompt = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, ClientSize = UIUtils.S(new Size(322, 120)), MaximizeBox = false, MinimizeBox = false,
                BackColor = UIColors.MainBg, Font = UIFonts.Regular(9) };
            var input = new TextBox { Text = initial, Width = UIUtils.S(282), Location = new Point(UIUtils.S(20),UIUtils.S(20)) };
            var ok = new SlimButton(LanguageManager.T("Menu.OK"), true) { DialogResult = DialogResult.OK,
                Location = new Point(UIUtils.S(224), UIUtils.S(66)) };
            var cancel = new SlimButton(LanguageManager.T("Menu.Cancel")) { DialogResult = DialogResult.Cancel,
                Location = new Point(UIUtils.S(138), UIUtils.S(66)) };
            prompt.Controls.AddRange([input, cancel, ok]);
            prompt.CancelButton = cancel;
            prompt.Shown += (_, _) => { input.Focus(); input.SelectAll(); };
            prompt.AcceptButton = ok;
            if (prompt.ShowDialog(owner) != DialogResult.OK) return null;
            return input.Text.Trim();
        }
    }

    public class SlimButton : Button
    {
        public SlimButton(string t, bool p = false, bool dashed = false)
        {
            Text = t;
            Font = UIFonts.Emphasis(t);
            Size = new Size(Math.Max(UIUtils.S(78), TextRenderer.MeasureText(t, Font).Width + UIUtils.S(24)), UIUtils.S(34));
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            BackColor = p ? UIColors.Primary : Color.White;
            ForeColor = p ? Color.White : UIColors.TextMain;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? UIColors.MainBg);
            var fill = BackColor;
            bool plain = fill.ToArgb() == Color.White.ToArgb();
            if (Enabled && Text.Length > 0 && !Text.StartsWith("#") && ClientRectangle.Contains(PointToClient(Cursor.Position)))
                fill = plain ? UIColors.MainBg : ControlPaint.Dark(fill, 0.05f);
            UIColors.Round(e.Graphics, new Rectangle(0, 0, Width-1, Height-1), UIUtils.S(8), fill,
                plain ? UIColors.Border : null);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4));
        }
    }

    public class SlimNavBtn : Button
    {
        public bool IsActive { get; set; }
        private readonly string _glyph;
        private Font _icons = new("Segoe MDL2 Assets", 11);
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            _icons.Dispose();
            _icons = new Font("Segoe MDL2 Assets", 11);
            Invalidate();
        }

        public SlimNavBtn(string text, string glyph)
        {
            _glyph = glyph;
            Text = text;
            Size = UIUtils.S(new Size(158, 39));
            Margin = UIUtils.S(new Padding(11, 2, 11, 2));
            Font = UIFonts.Emphasis(text, 10);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(UIColors.SidebarBg);
            var ink = IsActive ? UIColors.Primary : UIColors.TextSub;
            if (IsActive || ClientRectangle.Contains(PointToClient(Cursor.Position)))
                UIColors.Round(g, new Rectangle(0, 0, Width-1, Height-1), UIUtils.S(9), IsActive ? UIColors.NavSelected : UIColors.NavHover);
            if (IsActive)
                UIColors.Round(g, new Rectangle(0, Height/4, UIUtils.S(3), Height/2), 2, ink);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, _glyph, _icons, new Rectangle(UIUtils.S(12), 0, UIUtils.S(24), Height), ink, flags);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(UIUtils.S(40), 0, Width - UIUtils.S(45), Height), ink, flags);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4));
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) _icons.Dispose();
            base.Dispose(disposing);
        }
    }

    public class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }
}
