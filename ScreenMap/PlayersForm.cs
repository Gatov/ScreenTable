using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ScreenMap.Controls;
using ScreenMap.Logic;

namespace ScreenMap
{
    public partial class PlayersForm : DevExpress.XtraEditors.XtraForm
    {
        private readonly PlayerController _playerController;
        private readonly PlayersMapView _plyersView;
        private Rectangle _savedLocation;

        public bool IsFullscreen { get; private set; }
        public event Action FullscreenChanged;

        public PlayersForm(PlayerController playerController)
        {
            
            _playerController = playerController;
            InitializeComponent();
            _plyersView = new PlayersMapView();
            _plyersView.Dock = DockStyle.Fill;
            Controls.Add(_plyersView);
            
            playerController.SetView(_plyersView);
            this.KeyPreview = true;
            KeyDown+= OnKeyDown;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Alt == true && e.KeyCode == Keys.Enter)
            {
                if (IsFullscreen) ExitFullscreen();
                else ShowFullscreen(Screen.FromControl(this).Bounds);
                e.SuppressKeyPress = true;
            }
        }

        // The rest of the app keeps using this window, so closing it only hides it.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            ExitFullscreen();
            Hide();
        }

        /// <summary>Covers the given screen area, taskbar included.</summary>
        public void ShowFullscreen(Rectangle screenBounds)
        {
            if (!IsFullscreen)
                _savedLocation = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = screenBounds;
            IsFullscreen = true;
            FullscreenChanged?.Invoke();
        }

        public void ExitFullscreen()
        {
            if (!IsFullscreen) return;
            FormBorderStyle = FormBorderStyle.Sizable;
            // The window may have come from a screen that has since been unplugged.
            if (!Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(_savedLocation)))
                _savedLocation.Location = Screen.PrimaryScreen.WorkingArea.Location;
            Bounds = _savedLocation;
            IsFullscreen = false;
            FullscreenChanged?.Invoke();
        }

    }
}