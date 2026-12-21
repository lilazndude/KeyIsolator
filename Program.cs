using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace KeyIsolator
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\KeyIsolator_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("KeyIsolator is already running (check your system tray).", "KeyIsolator", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool startMinimized = args != null && args.Any(a =>
                    string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "/minimized", StringComparison.OrdinalIgnoreCase));

                Application.Run(new MainForm(startMinimized));
            }
        }
    }
}
