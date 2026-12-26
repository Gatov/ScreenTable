using System;
using DevExpress.LookAndFeel;
using DevExpress.Skins;
using DevExpress.UserSkins;
using System.Windows.Forms;
using DevExpress.XtraEditors;

namespace ScreenMap
{
    internal static class Program
    {
        /// <summary>
        /// The main entry point for the application. The first argument, if any, is the map to open:
        /// an image or its JSON file.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            WindowsFormsSettings.ForceDirectXPaint();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new GMMainForm(args.Length > 0 ? args[0] : null));
        }
    }
}
