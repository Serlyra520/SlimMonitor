using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using SlimMonitor.src.Core;
using SlimMonitor.src.UI.Controls;

namespace SlimMonitor.src.UI.SettingsPage
{
    public interface ISettingsPage
    {
        void Save();
        void OnShow();
    }

    public class SettingsPageBase : UserControl, ISettingsPage
    {
        protected Settings Config = null!;
        protected MainForm MainForm = null!;
        protected UIController UI = null!;
        
        // ★★★ Refresh Mechanism for Deferred Load ★★★
        protected List<Action> _refreshActions = new List<Action>();

        public static readonly Color GlobalBackColor = Color.FromArgb(249, 249, 249); 

        public SettingsPageBase() 
        {
            this.BackColor = GlobalBackColor; 
            this.Dock = DockStyle.Fill;
            this.DoubleBuffered = true;
        }

        public void SetContext(Settings cfg, MainForm form, UIController ui)
        {
            Config = cfg;
            MainForm = form;
            UI = ui;
        }

        public void RegisterRefresh(Action action)
        {
            _refreshActions.Add(action);
        }

        public virtual void OnShow()
        {
            foreach (var refresh in _refreshActions) refresh();
        }

        protected void AddDoubleClick(LiteSettingsGroup group, bool taskbar)
        {
            string[] actions =
            [
                LanguageManager.T(taskbar ? "Menu.ActionToggleVisible" : "Menu.ActionSwitchLayout"),
                LanguageManager.T("Menu.ActionTaskMgr"), LanguageManager.T("Menu.ActionSettings"),
                LanguageManager.T("Menu.ActionTrafficHistory")
            ];
            group.AddComboIndex(this, "Menu.DoubleClickAction", actions,
                () => taskbar ? Config.TaskbarDoubleClickAction : Config.MainFormDoubleClickAction,
                idx =>
                {
                    if (taskbar) Config.TaskbarDoubleClickAction = idx;
                    else Config.MainFormDoubleClickAction = idx;
                });
        }

        public virtual void Save()
        {
            // Immediate binding means we don't need to do anything here.
            // But we keep the method because ISettingsPage requires it.
        }

    }

    public abstract class GroupedSettingsPage : SettingsPageBase
    {
        private readonly BufferedPanel _container = new()
        {
            Dock = DockStyle.Fill, AutoScroll = true, Padding = UIUtils.S(new Padding(22, 0, 22, 0))
        };

        protected GroupedSettingsPage()
        {
            BackColor = UIColors.MainBg;
            Controls.Add(_container);
        }

        protected abstract void BuildGroups();

        public override void OnShow()
        {
            if (_container.Controls.Count > 0)
            {
                base.OnShow();
                return;
            }
            _container.SuspendLayout();
            try { BuildGroups(); }
            finally { _container.ResumeLayout(true); }
        }

        protected void AddCollapsedGroup(string titleKey, Action<LiteSettingsGroup> populate, Action? refresh = null)
        {
            var group = new LiteSettingsGroup(LanguageManager.T(titleKey));
            bool built = false;
            group.CollapseInitially(() =>
            {
                if (!built)
                {
                    group.SuspendLayout();
                    try { populate(group); }
                    finally { group.ResumeLayout(true); }
                    built = true;
                }
                refresh?.Invoke();
            });
            AddGroupToPage(group);
        }

        protected Panel AddGroupToPage(LiteSettingsGroup group)
        {
            var host = new Panel
            {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(0, 0, 0, UIUtils.S(14))
            };
            group.FinishLayout();
            host.Controls.Add(group);
            _container.Controls.Add(host);
            host.BringToFront();
            return host;
        }
    }
}
