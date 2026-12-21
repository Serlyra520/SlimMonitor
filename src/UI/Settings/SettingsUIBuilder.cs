using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SlimMonitor.Core;
using SlimMonitor.UI.Controls;

namespace SlimMonitor.UI.SettingsPage
{
    /// <summary>
    /// UI Builder Extension Methods
    /// Provides a fluent API for building settings UI
    /// </summary>
    public static class SettingsUIBuilder
    {
        // =============================================================
        //  Basic Inputs
        // =============================================================

        /// <summary>
        /// Adds a toggle switch (SlimCheck)
        /// </summary>
        public static SlimCheck AddToggle(this SlimSettingsGroup group, SettingsPageBase page, string titleKey, Func<bool> get, Action<bool> set)
        {
            var chk = new SlimCheck(get());
            
            // Immediate binding: Update Draft on Change
            chk.CheckedChanged += (s, e) => set(chk.Checked);
            page.RegisterRefresh(() => chk.Checked = get());
            
            group.AddItem(new SlimSettingsItem(LanguageManager.T(titleKey), chk));
            return chk;
        }

        /// <summary>
        /// Adds an integer input
        /// </summary>
        public static SlimNumberInput AddInt(this SlimSettingsGroup group, SettingsPageBase page, string titleKey, string unit, Func<int> get, Action<int> set, int width = 60, Color? color = null)
        {
            var input = new SlimNumberInput(get().ToString(), unit, "", width, color);
            input.Padding = UIUtils.S(new Padding(0, 5, 0, 1)); // Fix vertical alignment

            // Immediate Binding: Update Model on TextChange
            var (minimum, maximum) = titleKey switch
            {
                "Menu.AlertThreshold" => (30, 125),
                "Menu.TaskbarOffset" => (-8192, 8192),
                "Menu.TaskbarVerticalPadding" => (0, 32),
                _ => (0, 128)
            };
            input.Inner.TextChanged += (_, _) =>
            {
                bool valid = int.TryParse(input.Inner.Text, out int val) && val >= minimum && val <= maximum;
                input.Inner.ForeColor = valid ? color ?? UIColors.TextMain : UIColors.TextCrit;
                if (valid) set(val);
            };
            input.Inner.Leave += (_, _) => input.Inner.Text = get().ToString();
            page.RegisterRefresh(() => input.Inner.Text = get().ToString());
            
            group.AddItem(new SlimSettingsItem(LanguageManager.T(titleKey), input));
            return input;
        }

        /// <summary>
        /// Adds a double/float input
        /// </summary>
        public static SlimNumberInput AddDouble(this SlimSettingsGroup group, SettingsPageBase page, string titleKey, string unit, Func<double> get, Action<double> set, int width = 70)
        {
            var input = new SlimNumberInput(get().ToString(), unit, "", width);
            input.Padding = UIUtils.S(new Padding(0, 5, 0, 1));

            // Immediate binding
            input.Inner.TextChanged += (_, _) =>
            {
                bool valid = SlimNumberInput.TryNumber(input.Inner.Text, out double val) && val is >= 6 and <= 40;
                input.Inner.ForeColor = valid ? UIColors.TextMain : UIColors.TextCrit;
                if (valid) set(val);
            };
            input.Inner.Leave += (_, _) => input.Inner.Text = get().ToString();
            page.RegisterRefresh(() => input.Inner.Text = get().ToString());
            
            group.AddItem(new SlimSettingsItem(LanguageManager.T(titleKey), input));
            return input;
        }

        /// <summary>
        /// Adds a color picker
        /// </summary>
        public static SlimColorInput AddColor(this SlimSettingsGroup group, SettingsPageBase page, string titleKey, Func<string> get, Action<string> set)
        {
            var input = new SlimColorInput(get());
            input.Input.Padding = UIUtils.S(new Padding(0, 5, 0, 1));

            // Immediate binding
            input.Input.Inner.TextChanged += (_, _) =>
            {
                var hex = input.HexValue;
                if (hex.Length == 7 && hex[0] == '#' && hex.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
                    set(hex);
            };
            input.Input.Inner.Leave += (_, _) => input.HexValue = get();
            page.RegisterRefresh(() => input.HexValue = get());
            
            group.AddItem(new SlimSettingsItem(LanguageManager.T(titleKey), input));
            return input;
        }

        // =============================================================
        //  ComboBoxes
        // =============================================================

        /// <summary>
        /// Adds a ComboBox for a list of strings
        /// </summary>
        public static SlimComboBox AddCombo(this SlimSettingsGroup group, SettingsPageBase page, string titleKey, IEnumerable<string> items, Func<string> get, Action<string> set)
        {
            var cmb = new SlimComboBox();
            foreach (var i in items) cmb.Items.Add(i);
            
            // Initial selection
            string current = get();
            if (cmb.Items.Contains(current)) cmb.SelectedItem = current;
            else if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;

            // Immediate binding
            cmb.Inner.SelectionChangeCommitted += (_, _) => set(cmb.Text);
            page.RegisterRefresh(() => 
            {
                string current = get();
                if (cmb.Text == current) return;
                if (cmb.Items.Contains(current)) cmb.SelectedItem = current;
                else if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
            });
            
            // Auto-width logic
            AttachAutoWidth(cmb);

            group.AddItem(new SlimSettingsItem(LanguageManager.T(titleKey), cmb));
            return cmb;
        }

        /// <summary>
        /// Adds a ComboBox for an index-based selection
        /// </summary>
        public static SlimComboBox AddComboIndex(this SlimSettingsGroup group, SettingsPageBase page, string titleKey, IEnumerable<string> items, Func<int> get, Action<int> set)
        {
            var cmb = new SlimComboBox();
            foreach (var i in items) cmb.Items.Add(i);

            int idx = get();
            if (idx >= 0 && idx < cmb.Items.Count) cmb.SelectedIndex = idx;

            // 只保存有效选项，避免 ComboBox 初始化/刷新时的 -1 临时状态写坏配置
            cmb.Inner.SelectedIndexChanged += (s, e) => 
            {
                int selectedIndex = cmb.SelectedIndex;
                if (selectedIndex >= 0 && selectedIndex < cmb.Items.Count)
                    set(selectedIndex);
            };
            page.RegisterRefresh(() => 
            {
                int idx = get();
                if (idx >= 0 && idx < cmb.Items.Count) cmb.SelectedIndex = idx;
            });
            AttachAutoWidth(cmb);

            group.AddItem(new SlimSettingsItem(LanguageManager.T(titleKey), cmb));
            return cmb;
        }

        /// <summary>
        /// Adds a ComboBox for dynamic key-value pairs
        /// </summary>
        public static SlimComboBox AddComboPair(this SlimSettingsGroup group, SettingsPageBase page, string title, IEnumerable<(string Label, string Value)> options, Func<string> get, Action<string> set)
        {
            var cmb = new SlimComboBox();
            foreach (var opt in options) cmb.AddItem(opt.Label, opt.Value);
            cmb.SelectValue(get());
            // Immediate binding
            cmb.Inner.SelectionChangeCommitted += (_, _) => set(cmb.SelectedValue);
            page.RegisterRefresh(() => cmb.SelectValue(get()));
            AttachAutoWidth(cmb);

            group.AddItem(new SlimSettingsItem(title, cmb));
            return cmb;
        }

        private static void AttachAutoWidth(SlimComboBox cmb)
        {
            cmb.Inner.DropDown += (s, e) =>
            {
                var box = cmb.Inner;
                int maxWidth = box.Width;
                int scrollBarWidth = SystemInformation.VerticalScrollBarWidth;

                foreach (var item in box.Items)
                {
                    if (item == null) continue;
                    int w = TextRenderer.MeasureText(item.ToString(), box.Font).Width + scrollBarWidth + 10;
                    if (w > maxWidth) maxWidth = w;
                }
                box.DropDownWidth = Math.Min(maxWidth, Screen.FromControl(box).WorkingArea.Width);
            };
        }

        // =============================================================
        //  Advanced / Composite Rows
        // =============================================================

        /// <summary>
        /// Adds a specialized Action Row (Label + Control on Right)
        /// </summary>
        public static SlimActionRow AddAction(this SlimSettingsGroup group, string title, Control rightControl)
        {
            var row = new SlimActionRow(title, rightControl);
            group.AddFullItem(row);
            return row;
        }

        /// <summary>
        /// Shortcut for Action Row with a Link
        /// </summary>
        public static SlimActionRow AddLink(this SlimSettingsGroup group, string title, string linkText, Action onClick)
        {
            var link = new SlimLink(linkText, onClick);
            return group.AddAction(title, link);
        }

        /// <summary>
        /// Adds a Threshold Row (Warn -> Crit)
        /// </summary>
        public static SlimThresholdRow AddThreshold(this SlimSettingsGroup group, SettingsPageBase page, string title, string unit, ValueRange range)
        {
            var row = new SlimThresholdRow(page, title, unit, range);
            group.AddFullItem(row);
            return row;
        }

        /// <summary>
        /// Adds a Hint/Note Row
        /// </summary>
        public static SlimHintRow AddHint(this SlimSettingsGroup group, string text, int indent = 0)
        {
            var row = new SlimHintRow(text, indent);
            group.AddFullItem(row);
            return row;
        }
    }
}
