using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using TheDownIsland.Services;
using TheDownIsland.Windows;

namespace TheDownIsland.Views;

public partial class IslandPage : UserControl, IRefreshablePage
{
    private readonly MainController _c;
    private bool _loading = true;

    public IslandPage(MainController controller)
    {
        _c = controller;
        InitializeComponent();
        Loaded += (_, _) => { _loading = false; RefreshPage(); };
    }

    public void RefreshPage()
    {
        var s = _c.Settings.Current;
        _loading = true;
        try
        {
            SwTopmost.IsChecked = s.AlwaysOnTop;
            SwHover.IsChecked = s.ExpandOnHover;
            SwFullscreen.IsChecked = s.HideInFullscreen;
            SwIdle.IsChecked = s.HideWhenIdle;
            SwWave.IsChecked = s.MusicWaveform;
            ClickPin.IsChecked = s.ClickAction == "Pin";
            ClickCenter.IsChecked = s.ClickAction == "OpenCenter";
            DockCenter.IsChecked = s.Dock == "Center";
            DockLeft.IsChecked = s.Dock == "Left";
            DockRight.IsChecked = s.Dock == "Right";
            HoverSlider.Value = s.HoverDelayMs;
            HoverVal.Text = $"{s.HoverDelayMs:0} мс";
            CollapseSlider.Value = s.AutoCollapseMs;
            CollapseVal.Text = $"{s.AutoCollapseMs:0} мс";
            OffsetXSlider.Value = s.OffsetX;
            OffsetXVal.Text = $"{s.OffsetX:0} px";
            OffsetYSlider.Value = s.OffsetY;
            OffsetYVal.Text = $"{s.OffsetY:0} px";
            ModMedia.IsChecked = s.ModuleMedia;
            ModDashboard.IsChecked = s.ModuleDashboard;
            ModNotes.IsChecked = s.ModuleNotes;
            ModQuick.IsChecked = s.ModuleQuick;
            ModClipboard.IsChecked = s.ModuleClipboard;
            ModCommands.IsChecked = s.ModuleCommands;
        }
        finally { _loading = false; }
    }

    private void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not ToggleButton tb || tb.Tag is not string tag) return;
        bool value = tb.IsChecked == true;
        _c.Settings.Set(s =>
        {
            switch (tag)
            {
                case "AlwaysOnTop": s.AlwaysOnTop = value; break;
                case "ExpandOnHover": s.ExpandOnHover = value; break;
                case "HideInFullscreen": s.HideInFullscreen = value; break;
                case "HideWhenIdle": s.HideWhenIdle = value; break;
                case "MusicWaveform": s.MusicWaveform = value; break;
                case "ModuleMedia": s.ModuleMedia = value; break;
                case "ModuleDashboard": s.ModuleDashboard = value; break;
                case "ModuleNotes": s.ModuleNotes = value; break;
                case "ModuleQuick": s.ModuleQuick = value; break;
                case "ModuleClipboard": s.ModuleClipboard = value; break;
                case "ModuleCommands": s.ModuleCommands = value; break;
            }
        }, tag);
    }

    private void Click_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _c.Settings.Set(s => s.ClickAction = tag, nameof(Models.AppSettings.ClickAction));
    }

    private void Dock_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton rb || rb.Tag is not string tag) return;
        _c.Settings.Set(s =>
        {
            s.Dock = tag;
            s.OffsetX = 0;
        }, nameof(Models.AppSettings.Dock));
        _loading = true;
        try { OffsetXSlider.Value = 0; OffsetXVal.Text = "0 px"; } finally { _loading = false; }
    }

    private void Hover_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        HoverVal.Text = $"{v:0} мс";
        _c.Settings.Set(s => s.HoverDelayMs = (int)v, nameof(Models.AppSettings.HoverDelayMs));
    }

    private void Collapse_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        CollapseVal.Text = $"{v:0} мс";
        _c.Settings.Set(s => s.AutoCollapseMs = (int)v, nameof(Models.AppSettings.AutoCollapseMs));
    }

    private void OffsetX_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        OffsetXVal.Text = $"{v:0} px";
        _c.Settings.Set(s => s.OffsetX = v, nameof(Models.AppSettings.OffsetX));
    }

    private void OffsetY_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = Math.Round(e.NewValue);
        OffsetYVal.Text = $"{v:0} px";
        _c.Settings.Set(s => s.OffsetY = v, nameof(Models.AppSettings.OffsetY));
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.ResetIslandBehavior();
        _c.Toast("Поведение островка сброшено");
        RefreshPage();
    }
}
