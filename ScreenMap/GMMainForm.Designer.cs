using ScreenMap.Controls;

namespace ScreenMap
{
    partial class GMMainForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(GMMainForm));
            DevExpress.Utils.SuperToolTip superToolTip1 = new DevExpress.Utils.SuperToolTip();
            DevExpress.Utils.ToolTipTitleItem toolTipTitleItem1 = new DevExpress.Utils.ToolTipTitleItem();
            DevExpress.Utils.ToolTipItem toolTipItem1 = new DevExpress.Utils.ToolTipItem();
            DevExpress.Utils.SuperToolTip superToolTip2 = new DevExpress.Utils.SuperToolTip();
            DevExpress.Utils.ToolTipTitleItem toolTipTitleItem2 = new DevExpress.Utils.ToolTipTitleItem();
            DevExpress.Utils.ToolTipItem toolTipItem2 = new DevExpress.Utils.ToolTipItem();
            DevExpress.Utils.SuperToolTip superToolTip3 = new DevExpress.Utils.SuperToolTip();
            DevExpress.Utils.ToolTipTitleItem toolTipTitleItem3 = new DevExpress.Utils.ToolTipTitleItem();
            DevExpress.Utils.ToolTipItem toolTipItem3 = new DevExpress.Utils.ToolTipItem();
            DevExpress.Utils.SuperToolTip superToolTip4 = new DevExpress.Utils.SuperToolTip();
            DevExpress.Utils.ToolTipTitleItem toolTipTitleItem4 = new DevExpress.Utils.ToolTipTitleItem();
            DevExpress.Utils.ToolTipItem toolTipItem4 = new DevExpress.Utils.ToolTipItem();
            gmMapView1 = new GmMapView();
            barManager1 = new DevExpress.XtraBars.BarManager(components);
            bar1 = new DevExpress.XtraBars.Bar();
            barButtonItemSave = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemOpen = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemUndo = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemRedo = new DevExpress.XtraBars.BarButtonItem();
            barCheckItemPlayerWindow = new DevExpress.XtraBars.BarCheckItem();
            barCheckItemCalibrate = new DevExpress.XtraBars.BarCheckItem();
            barCheckItemMarks = new DevExpress.XtraBars.BarCheckItem();
            barCheckItemGrid = new DevExpress.XtraBars.BarCheckItem();
            barEditItemGridLevel = new DevExpress.XtraBars.BarEditItem();
            repositoryItemGridLevel = new DevExpress.XtraEditors.Repository.RepositoryItemZoomTrackBar();
            barButtonItemRevealAll = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemShare = new DevExpress.XtraBars.BarButtonItem();
            barCheckItemSecondScreen = new DevExpress.XtraBars.BarCheckItem();
            barButtonItemCamera = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemPreview = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemAutoSensitivity = new DevExpress.XtraBars.BarButtonItem();
            barButtonItemCalibrateLens = new DevExpress.XtraBars.BarButtonItem();
            barStaticItemCameraStatus = new DevExpress.XtraBars.BarStaticItem();
            barEditItemMinis = new DevExpress.XtraBars.BarEditItem();
            repositoryItemSpinEditMinis = new DevExpress.XtraEditors.Repository.RepositoryItemSpinEdit();
            barListItemBrushes = new DevExpress.XtraBars.BarListItem();
            bar3 = new DevExpress.XtraBars.Bar();
            barStaticItemHint = new DevExpress.XtraBars.BarStaticItem();
            barDockControlTop = new DevExpress.XtraBars.BarDockControl();
            barDockControlBottom = new DevExpress.XtraBars.BarDockControl();
            barDockControlLeft = new DevExpress.XtraBars.BarDockControl();
            barDockControlRight = new DevExpress.XtraBars.BarDockControl();
            xtraScrollableControl1 = new ScrollableContainer();
            ((System.ComponentModel.ISupportInitialize)barManager1).BeginInit();
            ((System.ComponentModel.ISupportInitialize)repositoryItemSpinEditMinis).BeginInit();
            ((System.ComponentModel.ISupportInitialize)repositoryItemGridLevel).BeginInit();
            xtraScrollableControl1.SuspendLayout();
            SuspendLayout();
            // 
            // gmMapView1
            // 
            gmMapView1.AllowDrop = true;
            gmMapView1.Appearance.BackColor = System.Drawing.SystemColors.Info;
            gmMapView1.Appearance.Options.UseBackColor = true;
            gmMapView1.Location = new System.Drawing.Point(0, 0);
            gmMapView1.Margin = new System.Windows.Forms.Padding(10, 10, 10, 10);
            gmMapView1.Name = "gmMapView1";
            gmMapView1.Size = new System.Drawing.Size(2048, 1923);
            gmMapView1.TabIndex = 0;
            gmMapView1.ZoomLevel = 1F;
            // 
            // barManager1
            // 
            barManager1.Bars.AddRange(new DevExpress.XtraBars.Bar[] { bar1, bar3 });
            barManager1.DockControls.Add(barDockControlTop);
            barManager1.DockControls.Add(barDockControlBottom);
            barManager1.DockControls.Add(barDockControlLeft);
            barManager1.DockControls.Add(barDockControlRight);
            barManager1.Form = this;
            barManager1.Items.AddRange(new DevExpress.XtraBars.BarItem[] { barCheckItemCalibrate, barButtonItemSave, barListItemBrushes, barCheckItemMarks, barStaticItemHint, barCheckItemGrid, barButtonItemShare, barButtonItemCamera, barButtonItemPreview, barStaticItemCameraStatus, barEditItemMinis, barButtonItemAutoSensitivity, barButtonItemCalibrateLens, barButtonItemRevealAll, barCheckItemSecondScreen, barButtonItemOpen, barButtonItemUndo, barButtonItemRedo, barCheckItemPlayerWindow, barEditItemGridLevel });
            barManager1.MaxItemId = 23;
            barManager1.RepositoryItems.AddRange(new DevExpress.XtraEditors.Repository.RepositoryItem[] { repositoryItemSpinEditMinis, repositoryItemGridLevel });
            barManager1.StatusBar = bar3;
            // 
            // bar1
            // 
            bar1.BarName = "Tools";
            bar1.DockCol = 0;
            bar1.DockRow = 0;
            bar1.DockStyle = DevExpress.XtraBars.BarDockStyle.Top;
            bar1.LinksPersistInfo.AddRange(new DevExpress.XtraBars.LinkPersistInfo[] { new DevExpress.XtraBars.LinkPersistInfo(barButtonItemOpen), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemSave), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemUndo, true), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemRedo), new DevExpress.XtraBars.LinkPersistInfo(barCheckItemCalibrate, true), new DevExpress.XtraBars.LinkPersistInfo(barCheckItemMarks), new DevExpress.XtraBars.LinkPersistInfo(barCheckItemGrid, true), new DevExpress.XtraBars.LinkPersistInfo(barEditItemGridLevel), new DevExpress.XtraBars.LinkPersistInfo(barListItemBrushes, true), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemRevealAll), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemShare, true), new DevExpress.XtraBars.LinkPersistInfo(barCheckItemPlayerWindow), new DevExpress.XtraBars.LinkPersistInfo(barCheckItemSecondScreen), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemCamera, true), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemPreview), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemAutoSensitivity), new DevExpress.XtraBars.LinkPersistInfo(barButtonItemCalibrateLens), new DevExpress.XtraBars.LinkPersistInfo(barEditItemMinis, true) });
            bar1.Text = "Tools";
            // 
            // barButtonItemSave
            // 
            barButtonItemSave.Caption = "Save";
            barButtonItemSave.Id = 2;
            barButtonItemSave.ItemShortcut = new DevExpress.XtraBars.BarShortcut(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.S);
            barButtonItemSave.Name = "barButtonItemSave";
            toolTipTitleItem1.Text = "Save (Ctrl+S)";
            toolTipItem1.Text = "Save current state of the map\r\nincluding revealed area and markers";
            superToolTip1.Items.Add(toolTipTitleItem1);
            superToolTip1.Items.Add(toolTipItem1);
            barButtonItemSave.SuperTip = superToolTip1;
            barButtonItemSave.ItemClick += barButtonItemSave_ItemClick;
            // 
            // barCheckItemCalibrate
            // 
            barCheckItemCalibrate.Caption = "Calibrate grid";
            barCheckItemCalibrate.Id = 1;
            barCheckItemCalibrate.Name = "barCheckItemCalibrate";
            toolTipTitleItem2.Text = "Calibration Tool";
            toolTipItem2.Text = "Drag a square over several grid cells\r\nMouse Wheel - change the number of cells\r\nShift-Wheel or arrow keys - fine tune";
            superToolTip2.Items.Add(toolTipTitleItem2);
            superToolTip2.Items.Add(toolTipItem2);
            barCheckItemCalibrate.SuperTip = superToolTip2;
            barCheckItemCalibrate.CheckedChanged += BarCheckItemCalibrateCheckedChanged;
            // 
            // barCheckItemMarks
            // 
            barCheckItemMarks.Caption = "Marks";
            barCheckItemMarks.Id = 5;
            barCheckItemMarks.Name = "barCheckItemMarks";
            toolTipTitleItem3.Text = "Marking tool (M)";
            toolTipItem3.Text = "Mouse Wheel - cycle through colors\r\nL-Button - Set marker (brush size)\r\nCtrl-L-Button - Clear marker";
            superToolTip3.Items.Add(toolTipTitleItem3);
            superToolTip3.Items.Add(toolTipItem3);
            barCheckItemMarks.SuperTip = superToolTip3;
            barCheckItemMarks.CheckedChanged += barCheckItemMarks_CheckedChanged;
            //
            // barButtonItemOpen
            //
            barButtonItemOpen.Caption = "Open";
            barButtonItemOpen.Id = 18;
            barButtonItemOpen.ItemShortcut = new DevExpress.XtraBars.BarShortcut(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.O);
            barButtonItemOpen.Name = "barButtonItemOpen";
            barButtonItemOpen.ItemClick += barButtonItemOpen_ItemClick;
            //
            // barButtonItemUndo
            //
            barButtonItemUndo.Caption = "Undo";
            barButtonItemUndo.Id = 19;
            barButtonItemUndo.ItemShortcut = new DevExpress.XtraBars.BarShortcut(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z);
            barButtonItemUndo.Name = "barButtonItemUndo";
            barButtonItemUndo.ItemClick += barButtonItemUndo_ItemClick;
            //
            // barButtonItemRedo
            //
            barButtonItemRedo.Caption = "Redo";
            barButtonItemRedo.Id = 20;
            barButtonItemRedo.ItemShortcut = new DevExpress.XtraBars.BarShortcut(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Y);
            barButtonItemRedo.Name = "barButtonItemRedo";
            barButtonItemRedo.ItemClick += barButtonItemRedo_ItemClick;
            //
            // barCheckItemPlayerWindow
            //
            barCheckItemPlayerWindow.Caption = "Player window";
            barCheckItemPlayerWindow.Id = 21;
            barCheckItemPlayerWindow.Name = "barCheckItemPlayerWindow";
            barCheckItemPlayerWindow.CheckedChanged += barCheckItemPlayerWindow_CheckedChanged;
            //
            // barCheckItemGrid
            //
            barCheckItemGrid.Caption = "Grid";
            barCheckItemGrid.Id = 7;
            barCheckItemGrid.Name = "barCheckItemGrid";
            barCheckItemGrid.Checked = true;
            barCheckItemGrid.CheckedChanged += barCheckItemGrid_CheckedChanged;
            //
            // barEditItemGridLevel
            //
            barEditItemGridLevel.Caption = "Grid strength";
            barEditItemGridLevel.Edit = repositoryItemGridLevel;
            barEditItemGridLevel.EditWidth = 120;
            barEditItemGridLevel.Id = 22;
            barEditItemGridLevel.Name = "barEditItemGridLevel";
            //
            // repositoryItemGridLevel
            //
            repositoryItemGridLevel.Name = "repositoryItemGridLevel";
            repositoryItemGridLevel.EditValueChanged += repositoryItemGridLevel_EditValueChanged;
            repositoryItemGridLevel.MouseUp += repositoryItemGridLevel_MouseUp;
            //
            // barButtonItemRevealAll
            //
            barButtonItemRevealAll.Caption = "Reveal all";
            barButtonItemRevealAll.Id = 16;
            barButtonItemRevealAll.Name = "barButtonItemRevealAll";
            barButtonItemRevealAll.ItemClick += barButtonItemRevealAll_ItemClick;
            //
            // barButtonItemShare
            //
            barButtonItemShare.Caption = "Share";
            barButtonItemShare.Id = 8;
            barButtonItemShare.Name = "barButtonItemShare";
            barButtonItemShare.ItemClick += barButtonItemShare_ItemClick;
            //
            // barCheckItemSecondScreen
            //
            barCheckItemSecondScreen.Caption = "Second screen";
            barCheckItemSecondScreen.Id = 17;
            barCheckItemSecondScreen.Name = "barCheckItemSecondScreen";
            barCheckItemSecondScreen.CheckedChanged += barCheckItemSecondScreen_CheckedChanged;
            //
            // barButtonItemCamera
            //
            barButtonItemCamera.Caption = "Camera...";
            barButtonItemCamera.Id = 9;
            barButtonItemCamera.Name = "barButtonItemCamera";
            barButtonItemCamera.ItemClick += barButtonItemCamera_ItemClick;
            //
            // barButtonItemPreview
            //
            barButtonItemPreview.Caption = "Preview";
            barButtonItemPreview.Id = 11;
            barButtonItemPreview.Name = "barButtonItemPreview";
            barButtonItemPreview.ItemClick += barButtonItemPreview_ItemClick;
            //
            // barButtonItemAutoSensitivity
            //
            barButtonItemAutoSensitivity.Caption = "Auto-sensitivity";
            barButtonItemAutoSensitivity.Id = 14;
            barButtonItemAutoSensitivity.Name = "barButtonItemAutoSensitivity";
            barButtonItemAutoSensitivity.ItemClick += barButtonItemAutoSensitivity_ItemClick;
            //
            // barButtonItemCalibrateLens
            //
            barButtonItemCalibrateLens.Caption = "Calibrate lens";
            barButtonItemCalibrateLens.Id = 15;
            barButtonItemCalibrateLens.Name = "barButtonItemCalibrateLens";
            barButtonItemCalibrateLens.ItemClick += barButtonItemCalibrateLens_ItemClick;
            //
            // barStaticItemCameraStatus
            //
            barStaticItemCameraStatus.Caption = "Camera: off";
            barStaticItemCameraStatus.Id = 10;
            barStaticItemCameraStatus.Name = "barStaticItemCameraStatus";
            //
            // barEditItemMinis
            //
            barEditItemMinis.Caption = "Minis";
            barEditItemMinis.Edit = repositoryItemSpinEditMinis;
            barEditItemMinis.EditWidth = 60;
            barEditItemMinis.Id = 12;
            barEditItemMinis.Name = "barEditItemMinis";
            barEditItemMinis.EditValueChanged += barEditItemMinis_EditValueChanged;
            //
            // repositoryItemSpinEditMinis
            //
            repositoryItemSpinEditMinis.AutoHeight = false;
            repositoryItemSpinEditMinis.IsFloatValue = false;
            repositoryItemSpinEditMinis.MaxValue = new decimal(new int[] { 20, 0, 0, 0 });
            repositoryItemSpinEditMinis.MinValue = new decimal(new int[] { 0, 0, 0, 0 });
            repositoryItemSpinEditMinis.Name = "repositoryItemSpinEditMinis";
            //
            // barListItemBrushes
            // 
            barListItemBrushes.Caption = "3";
            barListItemBrushes.Id = 3;
            barListItemBrushes.Name = "barListItemBrushes";
            barListItemBrushes.Strings.AddRange(new object[] { "0.5", "1", "2", "3", "4", "5", "8", "12" });
            toolTipTitleItem4.Text = "Brush Size ([ and ])";
            toolTipItem4.Text = "Brush size in cells";
            superToolTip4.Items.Add(toolTipTitleItem4);
            superToolTip4.Items.Add(toolTipItem4);
            barListItemBrushes.SuperTip = superToolTip4;
            barListItemBrushes.ListItemClick += barListItemBrushes_ListItemClick;
            // 
            // bar3
            // 
            bar3.BarName = "Status bar";
            bar3.CanDockStyle = DevExpress.XtraBars.BarCanDockStyle.Bottom;
            bar3.DockCol = 0;
            bar3.DockRow = 0;
            bar3.DockStyle = DevExpress.XtraBars.BarDockStyle.Bottom;
            bar3.LinksPersistInfo.AddRange(new DevExpress.XtraBars.LinkPersistInfo[] { new DevExpress.XtraBars.LinkPersistInfo(barStaticItemHint), new DevExpress.XtraBars.LinkPersistInfo(barStaticItemCameraStatus, true) });
            bar3.OptionsBar.AllowQuickCustomization = false;
            bar3.OptionsBar.DrawDragBorder = false;
            bar3.OptionsBar.UseWholeRow = true;
            bar3.Text = "Status bar";
            // 
            // barStaticItemHint
            // 
            barStaticItemHint.Caption = "Click Open, or drop the image file or json file of the map here";
            barStaticItemHint.Id = 6;
            barStaticItemHint.Name = "barStaticItemHint";
            // 
            // barDockControlTop
            // 
            barDockControlTop.CausesValidation = false;
            barDockControlTop.Dock = System.Windows.Forms.DockStyle.Top;
            barDockControlTop.Location = new System.Drawing.Point(0, 0);
            barDockControlTop.Manager = barManager1;
            barDockControlTop.Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            barDockControlTop.Size = new System.Drawing.Size(1938, 78);
            // 
            // barDockControlBottom
            // 
            barDockControlBottom.CausesValidation = false;
            barDockControlBottom.Dock = System.Windows.Forms.DockStyle.Bottom;
            barDockControlBottom.Location = new System.Drawing.Point(0, 804);
            barDockControlBottom.Manager = barManager1;
            barDockControlBottom.Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            barDockControlBottom.Size = new System.Drawing.Size(1938, 42);
            // 
            // barDockControlLeft
            // 
            barDockControlLeft.CausesValidation = false;
            barDockControlLeft.Dock = System.Windows.Forms.DockStyle.Left;
            barDockControlLeft.Location = new System.Drawing.Point(0, 78);
            barDockControlLeft.Manager = barManager1;
            barDockControlLeft.Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            barDockControlLeft.Size = new System.Drawing.Size(0, 726);
            // 
            // barDockControlRight
            // 
            barDockControlRight.CausesValidation = false;
            barDockControlRight.Dock = System.Windows.Forms.DockStyle.Right;
            barDockControlRight.Location = new System.Drawing.Point(1938, 78);
            barDockControlRight.Manager = barManager1;
            barDockControlRight.Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            barDockControlRight.Size = new System.Drawing.Size(0, 726);
            // 
            // xtraScrollableControl1
            // 
            xtraScrollableControl1.Controls.Add(gmMapView1);
            xtraScrollableControl1.Dock = System.Windows.Forms.DockStyle.Fill;
            xtraScrollableControl1.Location = new System.Drawing.Point(0, 78);
            xtraScrollableControl1.Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            xtraScrollableControl1.Name = "xtraScrollableControl1";
            xtraScrollableControl1.Size = new System.Drawing.Size(1938, 726);
            xtraScrollableControl1.TabIndex = 5;
            // 
            // GMMainForm
            // 
            AutoScaleDimensions = new System.Drawing.SizeF(12F, 25F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            ClientSize = new System.Drawing.Size(1938, 846);
            Controls.Add(xtraScrollableControl1);
            Controls.Add(barDockControlLeft);
            Controls.Add(barDockControlRight);
            Controls.Add(barDockControlBottom);
            Controls.Add(barDockControlTop);
            IconOptions.Icon = (System.Drawing.Icon)resources.GetObject("GMMainForm.IconOptions.Icon");
            Margin = new System.Windows.Forms.Padding(6, 6, 6, 6);
            Name = "GMMainForm";
            Text = "GM View";
            ((System.ComponentModel.ISupportInitialize)barManager1).EndInit();
            ((System.ComponentModel.ISupportInitialize)repositoryItemSpinEditMinis).EndInit();
            ((System.ComponentModel.ISupportInitialize)repositoryItemGridLevel).EndInit();
            xtraScrollableControl1.ResumeLayout(false);
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private GmMapView gmMapView1;
        private DevExpress.XtraBars.BarManager barManager1;
        private DevExpress.XtraBars.Bar bar1;
        private DevExpress.XtraBars.Bar bar3;
        private DevExpress.XtraBars.BarDockControl barDockControlTop;
        private DevExpress.XtraBars.BarDockControl barDockControlBottom;
        private DevExpress.XtraBars.BarDockControl barDockControlLeft;
        private DevExpress.XtraBars.BarDockControl barDockControlRight;
        private DevExpress.XtraBars.BarCheckItem barCheckItemCalibrate;
        private DevExpress.XtraBars.BarButtonItem barButtonItemSave;
        private DevExpress.XtraBars.BarButtonItem barButtonItemOpen;
        private DevExpress.XtraBars.BarButtonItem barButtonItemUndo;
        private DevExpress.XtraBars.BarButtonItem barButtonItemRedo;
        private DevExpress.XtraBars.BarCheckItem barCheckItemPlayerWindow;
        private ScrollableContainer xtraScrollableControl1;
        private DevExpress.XtraBars.BarListItem barListItemBrushes;
        private DevExpress.XtraBars.BarCheckItem barCheckItemMarks;
        private DevExpress.XtraBars.BarStaticItem barStaticItemHint;
        private DevExpress.XtraBars.BarCheckItem barCheckItemGrid;
        private DevExpress.XtraBars.BarEditItem barEditItemGridLevel;
        private DevExpress.XtraEditors.Repository.RepositoryItemZoomTrackBar repositoryItemGridLevel;
        private DevExpress.XtraBars.BarButtonItem barButtonItemRevealAll;
        private DevExpress.XtraBars.BarButtonItem barButtonItemShare;
        private DevExpress.XtraBars.BarCheckItem barCheckItemSecondScreen;
        private DevExpress.XtraBars.BarButtonItem barButtonItemCamera;
        private DevExpress.XtraBars.BarButtonItem barButtonItemPreview;
        private DevExpress.XtraBars.BarButtonItem barButtonItemAutoSensitivity;
        private DevExpress.XtraBars.BarButtonItem barButtonItemCalibrateLens;
        private DevExpress.XtraBars.BarStaticItem barStaticItemCameraStatus;
        private DevExpress.XtraBars.BarEditItem barEditItemMinis;
        private DevExpress.XtraEditors.Repository.RepositoryItemSpinEdit repositoryItemSpinEditMinis;
    }
}