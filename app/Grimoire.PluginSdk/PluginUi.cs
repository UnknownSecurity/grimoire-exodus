using System;
using System.Windows.Forms;

namespace Grimoire.PluginSdk
{
    /// <summary>Small native UI helpers. Call these within Ui.ShowAsync's factory or Window.UpdateAsync.</summary>
    public static class PluginUi
    {
        public static FlowLayoutPanel Panel(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, Padding = new Padding(12) };
            panel.Controls.AddRange(controls);
            return panel;
        }
        public static Label Label(string text) => new Label { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 6) };
        public static Button Button(string text, EventHandler onClick)
        {
            var button = new Button { Text = text, AutoSize = true, UseVisualStyleBackColor = true };
            button.Click += onClick;
            return button;
        }
        public static CheckBox Toggle(string text, bool value, EventHandler onChange)
        {
            var toggle = new CheckBox { Text = text, Checked = value, AutoSize = true };
            toggle.CheckedChanged += onChange;
            return toggle;
        }
    }
}
