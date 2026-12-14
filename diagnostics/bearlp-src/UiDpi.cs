using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace bearlp
{
    // This application uses a fixed system DPI. Label bitmap/print DPI is independent.
    internal static class UiDpi
    {
        private sealed class Applied { }
        private static readonly ConditionalWeakTable<ContainerControl, Applied> configured =
            new ConditionalWeakTable<ContainerControl, Applied>();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        internal static int SystemDpi { get; private set; } = 96;

        internal static void Enable()
        {
            try { SetProcessDPIAware(); SystemDpi = (int)GetDpiForSystem(); }
            catch (EntryPointNotFoundException) { }
        }

        internal static int Scale(Control control, int value)
        {
            // Framework DeviceDpi stays 96 unless its separate DPI opt-in is enabled.
            // The system-aware process and native text metrics already use the system DPI.
            return (int)Math.Round(value * SystemDpi / 96.0);
        }

        internal static void Configure(ContainerControl control)
        {
            if (control == null || configured.TryGetValue(control, out _)) return;
            configured.Add(control, new Applied());
            control.SuspendLayout();
            try
            {
                if (control.Font.Name == Control.DefaultFont.Name) control.Font = Theme.Regular(9f);
                control.AutoScaleDimensions = new SizeF(96, 96);
                control.AutoScaleMode = AutoScaleMode.Dpi;
            }
            finally { control.ResumeLayout(true); }
            control.PerformAutoScale();
        }
    }
}
