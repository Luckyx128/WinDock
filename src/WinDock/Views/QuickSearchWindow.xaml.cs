using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinDock.Interop;
using WinDock.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace WinDock.Views;

/// <summary>
/// Quick search bar opened by the global shortcut: types to find apps, recent files and settings pages.
/// Enter opens, arrows choose, Esc or a click outside closes.
/// </summary>
public partial class QuickSearchWindow : Window
{
    private readonly QuickSearchService _service;
    private List<QuickSearchResult> _recent = new();

    /// <summary>Asks the app to open the settings window on a tab.</summary>
    public event Action<int>? OpenSettingsRequested;

    public QuickSearchWindow(QuickSearchService service)
    {
        InitializeComponent();
        _service = service;
        _service.AppsLoaded += () => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Refresh(); }));
        Deactivated += (_, _) => Hide();
    }

    public string ShortcutText { set => ShortcutHint.Text = value + "  ·  Esc fecha"; }

    /// <summary>Opens the bar empty, centered in the upper third of the monitor under the cursor.</summary>
    public void ShowSearch()
    {
        _service.RefreshAppsIfStale();
        _recent = QuickSearchService.LoadRecent();
        QueryBox.Text = string.Empty;
        Refresh();
        if (!IsVisible) Show();
        Place();
        Activate();
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    /// <summary>Fills the list for a query without showing the window (snapshot mode).</summary>
    public void Preview(string query, List<QuickSearchResult> recent)
    {
        _recent = recent;
        QueryBox.Text = query;
        Refresh();
    }

    private void Place()
    {
        UpdateLayout();
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int x = area.Left + (area.Width - w) / 2;
        int y = area.Top + area.Height / 5;
        Win32Interop.SetWindowPos(new WindowInteropHelper(this).Handle, Win32Interop.HWND_TOPMOST, x, y, 0, 0, Win32Interop.SWP_NOSIZE);
    }

    private void Refresh()
    {
        string q = QueryBox.Text;
        Placeholder.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var results = _service.Search(q, _recent);
        ResultsList.ItemsSource = results;
        if (results.Count > 0) ResultsList.SelectedIndex = 0;
        SectionLabel.Text = q.Trim().Length == 0 ? "RECENTES" : "RESULTADOS";
        SectionLabel.Visibility = results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Text = q.Trim().Length == 0 ? "Nenhum arquivo recente" : "Nada encontrado";
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void QueryBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        int count = ResultsList.Items.Count;
        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                e.Handled = true;
                break;
            case Key.Down when count > 0:
                ResultsList.SelectedIndex = (ResultsList.SelectedIndex + 1) % count;
                e.Handled = true;
                break;
            case Key.Up when count > 0:
                ResultsList.SelectedIndex = (ResultsList.SelectedIndex - 1 + count) % count;
                e.Handled = true;
                break;
            case Key.Enter:
                Open(ResultsList.SelectedItem as QuickSearchResult);
                e.Handled = true;
                break;
        }
    }

    private void ResultsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is QuickSearchResult r) Open(r);
    }

    private void Open(QuickSearchResult? r)
    {
        if (r == null) return;
        Hide();
        if (r.Kind == QuickSearchKind.Setting) OpenSettingsRequested?.Invoke(r.SettingsTab);
        else QuickSearchService.Launch(r);
    }
}
