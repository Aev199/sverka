using System.ComponentModel;
using Avalonia.Controls;
using SectionApp.Controls;
using SectionApp.ViewModels;

namespace SectionApp.Views;

public partial class ProfileView : UserControl
{
    ProfileViewModel? profile;
    EmbeddedWebView? webView;
    bool updatingSelection;

    public ProfileView()
    {
        InitializeComponent();
        Loaded += (_, _) => Observe(DataContext as ProfileViewModel);
        Unloaded += (_, _) => Observe(null);
        DataContextChanged += (_, _) =>
        {
            if (IsLoaded) Observe(DataContext as ProfileViewModel);
        };
        // SelectedItems is read-only in DataGrid. Bridge the whole selection, not its last focused row.
        PileGrid.SelectionChanged += (_, _) =>
        {
            if (!updatingSelection) profile?.SelectPileRows(PileGrid.SelectedItems.Cast<PileRowViewModel>().ToList());
        };
    }

    void Observe(ProfileViewModel? value)
    {
        if (profile is not null) profile.PropertyChanged -= ProfileChanged;
        profile = value;
        if (profile is not null) profile.PropertyChanged += ProfileChanged;
        SyncGrid();
        SyncWebView();
    }

    void ProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProfileViewModel.SelectedPiles)) SyncGrid();
        else if (e.PropertyName is nameof(ProfileViewModel.Show3DView) or nameof(ProfileViewModel.ScenePath)) SyncWebView();
    }

    void SyncWebView()
    {
        if (profile is not { Show3DView: true, IsEmbedded3DSupported: true })
        {
            if (webView is not null)
            {
                webView.Failed -= OnWebViewFailed;
                webView = null;
            }
            WebViewHost.Content = null;
            return;
        }

        if (webView is null)
        {
            try
            {
                var view = new EmbeddedWebView { SourcePath = profile.ScenePath };
                view.Failed += OnWebViewFailed;
                webView = view;
                WebViewHost.Content = view;
            }
            catch (Exception)
            {
                OnWebViewFailed("WebView2 unavailable");
            }
        }
        else
        {
            webView.SourcePath = profile.ScenePath;
        }
    }

    void OnWebViewFailed(string _)
    {
        if (webView is not null)
        {
            webView.Failed -= OnWebViewFailed;
            webView = null;
        }
        WebViewHost.Content = null;
        if (profile is not null)
            profile.Status = "Встроенный 3D-вид недоступен — используйте «В браузере»";
    }

    void SyncGrid()
    {
        if (profile is null || updatingSelection) return;
        var ids = profile.SelectedPiles.ToHashSet();
        var selected = PileGrid.SelectedItems;
        if (ids.SetEquals(selected.Cast<PileRowViewModel>().Select(r => r.Pile.Pile))) return;
        updatingSelection = true;
        try
        {
            selected.Clear();
            foreach (var row in profile.PileRows)
                if (ids.Contains(row.Pile.Pile)) selected.Add(row);
        }
        finally { updatingSelection = false; }
    }
}
