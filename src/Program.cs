using System;
using System.Threading;
using System.Windows.Forms;

namespace Tool17
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool ownsMutex;
            using (Mutex mutex = new Mutex(true, "Local\\Tool17JobWorkbench.SingleInstance", out ownsMutex))
            {
                if (!ownsMutex)
                {
                    MessageBox.Show("求职工作台已经在运行。请切换到已打开的窗口。", "求职工作台", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try { Application.Run(new WorkbenchForm()); }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
