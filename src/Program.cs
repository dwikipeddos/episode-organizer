using System;
using System.Threading;
using System.Windows.Forms;

namespace EpisodeOrganizer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                ShowFatalError(e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                ShowFatalError(e.ExceptionObject as Exception);
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                ShowFatalError(ex);
            }
        }

        private static void ShowFatalError(Exception exception)
        {
            string message = exception == null ? "An unknown error occurred." : exception.Message;
            MessageBox.Show(
                "Episode Organizer hit an unexpected error:" + Environment.NewLine + Environment.NewLine + message,
                "Episode Organizer",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
