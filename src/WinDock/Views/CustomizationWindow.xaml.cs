using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using WinDock.Interop;
using WinDock.ViewModels;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using MessageBox = System.Windows.MessageBox;

namespace WinDock.Views;

public partial class CustomizationWindow : Window
{
    private readonly MainViewModel _viewModel;
    private int _lastSelectedCategoryIndex = 0;
    private bool _isSearching = false;

    public CustomizationWindow(MainViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            // Ativa o Dark Mode nativo do DWM do Windows 11 na barra de título e botões
            int darkMode = 1;
            Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            // Garante os cantos arredondados nativos do Windows 11 (DWMWCP_ROUND = 2)
            int cornerPreference = Win32Interop.DWMWCP_ROUND;
            Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPreference, sizeof(int));
        }
    }

    public void SelectTab(int index)
    {
        if (SidebarList != null && index >= 0 && index < SidebarList.Items.Count)
        {
            SidebarList.SelectedIndex = index;
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchBox.Text.Trim();
        if (!string.IsNullOrEmpty(query))
        {
            if (!_isSearching)
            {
                _lastSelectedCategoryIndex = SidebarList.SelectedIndex;
                _isSearching = true;
            }

            if (ClearSearchButton != null)
            {
                ClearSearchButton.Visibility = Visibility.Visible;
            }

            if (SidebarList.SelectedIndex != 5)
            {
                SidebarList.SelectedIndex = 5; // Switch to "Ver Tudo" tab
            }

            FilterAllCards(query);
        }
        else
        {
            if (ClearSearchButton != null)
            {
                ClearSearchButton.Visibility = Visibility.Collapsed;
            }

            if (_isSearching)
            {
                _isSearching = false;
                SidebarList.SelectedIndex = _lastSelectedCategoryIndex >= 0 ? _lastSelectedCategoryIndex : 0;
            }

            FilterAllCards(string.Empty);
        }
    }

    // Horizontal chip rows scroll with the mouse wheel (AGENTS.md §5).
    private void HorizontalChips_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer scroller && scroller.ScrollableWidth > 0)
        {
            scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta / 3.0);
            e.Handled = true;
        }
    }

    private void ClearSearchButton_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
    }

    private void SidebarList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isSearching && SidebarList != null && SidebarList.SelectedIndex >= 0)
        {
            _lastSelectedCategoryIndex = SidebarList.SelectedIndex;
        }
    }

    /// <summary>Page change in Settings: the new page fades in while sliding up a few pixels (motion tokens).</summary>
    private void SettingsPages_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, SettingsPages) || !IsLoaded) return;
        var duration = (Duration)FindResource("MotionMedium");
        var ease = (System.Windows.Media.Animation.IEasingFunction)FindResource("EaseOutCubic");
        double distance = (double)FindResource("MotionSlideDistance");
        SettingsPages.BeginAnimation(OpacityProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        SettingsPagesShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(distance, 0, duration) { EasingFunction = ease });
    }

    private void FilterAllCards(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            if (WidgetsGroup != null) WidgetsGroup.Visibility = Visibility.Visible;
            if (DesktopWidgetsGroup != null) DesktopWidgetsGroup.Visibility = Visibility.Visible;
            if (AppsGroup != null) AppsGroup.Visibility = Visibility.Visible;
            if (ShortcutsGroup != null) ShortcutsGroup.Visibility = Visibility.Visible;
            if (ThemesGroup != null) ThemesGroup.Visibility = Visibility.Visible;
            if (BehaviorGroup != null) BehaviorGroup.Visibility = Visibility.Visible;
            return;
        }

        string q = query.ToLowerInvariant();
        bool matchWidgets = q.Contains("widg") || q.Contains("cpu") || q.Contains("ram") || q.Contains("gpu") ||
                            q.Contains("med") || q.Contains("you") || q.Contains("steam") || q.Contains("disc") ||
                            q.Contains("ia") || q.Contains("ai") || q.Contains("relog") || q.Contains("cloc") ||
                            q.Contains("hardw") || q.Contains("gauge") || q.Contains("telemetr");

        bool matchDesktop = q.Contains("desk") || q.Contains("área") || q.Contains("area") ||
                            q.Contains("grad") || q.Contains("grid") || q.Contains("post") ||
                            q.Contains("wall") || q.Contains("larg") || q.Contains("limite");

        bool matchApps = q.Contains("app") || q.Contains("ord") || q.Contains("fil") || q.Contains("doc") ||
                         q.Contains("mov") || q.Contains("fix") || q.Contains("desafix") || q.Contains("foco") ||
                         q.Contains("esquerd") || q.Contains("direit");

        bool matchShortcuts = q.Contains("atalh") || q.Contains("short") || q.Contains("janel") || q.Contains("nov") ||
                              q.Contains("exec") || q.Contains("exe") || q.Contains("lnk") || q.Contains("adicion");

        bool matchThemes = q.Contains("tem") || q.Contains("cor") || q.Contains("accent") || q.Contains("palet") ||
                           q.Contains("estil") || q.Contains("dark") || q.Contains("glass") || q.Contains("transp");

        bool matchBehavior = q.Contains("comp") || q.Contains("pos") || q.Contains("top") || q.Contains("bas") ||
                             q.Contains("barr") || q.Contains("nativ") || q.Contains("sist");

        if (!matchWidgets && !matchDesktop && !matchApps && !matchShortcuts && !matchThemes && !matchBehavior)
        {
            matchWidgets = true;
            matchDesktop = true;
            matchApps = true;
            matchShortcuts = true;
            matchThemes = true;
            matchBehavior = true;
        }

        if (WidgetsGroup != null) WidgetsGroup.Visibility = matchWidgets ? Visibility.Visible : Visibility.Collapsed;
        if (DesktopWidgetsGroup != null) DesktopWidgetsGroup.Visibility = (matchDesktop || matchWidgets) ? Visibility.Visible : Visibility.Collapsed;
        if (AppsGroup != null) AppsGroup.Visibility = matchApps ? Visibility.Visible : Visibility.Collapsed;
        if (ShortcutsGroup != null) ShortcutsGroup.Visibility = matchShortcuts ? Visibility.Visible : Visibility.Collapsed;
        if (ThemesGroup != null) ThemesGroup.Visibility = matchThemes ? Visibility.Visible : Visibility.Collapsed;
        if (BehaviorGroup != null) BehaviorGroup.Visibility = matchBehavior ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WidthPreset340_Click(object sender, RoutedEventArgs e) => _viewModel.DesktopWidgetsWidthDip = 340;
    private void WidthPreset380_Click(object sender, RoutedEventArgs e) => _viewModel.DesktopWidgetsWidthDip = 380;
    private void WidthPreset440_Click(object sender, RoutedEventArgs e) => _viewModel.DesktopWidgetsWidthDip = 440;
    private void WidthPreset520_Click(object sender, RoutedEventArgs e) => _viewModel.DesktopWidgetsWidthDip = 520;

    private void BrowseFileButton_Click(object sender, RoutedEventArgs e)
    {
        var openFileDialog = new OpenFileDialog
        {
            Title = "Selecionar Aplicativo ou Atalho",
            Filter = "Programas e Atalhos (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|Todos os Arquivos (*.*)|*.*",
            CheckFileExists = true
        };

        if (openFileDialog.ShowDialog(this) == true)
        {
            ShortcutPathTextBox.Text = openFileDialog.FileName;
            if (string.IsNullOrWhiteSpace(ShortcutNameTextBox.Text))
            {
                ShortcutNameTextBox.Text = Path.GetFileNameWithoutExtension(openFileDialog.FileName);
            }
        }
    }

    private void AddShortcutButton_Click(object sender, RoutedEventArgs e)
    {
        string path = ShortcutPathTextBox.Text.Trim();
        string name = ShortcutNameTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show(this, "Por favor, selecione ou digite o caminho do aplicativo.", "WinDock", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            name = Path.GetFileNameWithoutExtension(path);
        }

        _viewModel.AddShortcut(name, path);

        ShortcutNameTextBox.Clear();
        ShortcutPathTextBox.Clear();
    }
}
