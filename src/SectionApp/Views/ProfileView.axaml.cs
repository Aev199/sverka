using System.ComponentModel;
using Avalonia.Controls;
using SectionApp.ViewModels;

namespace SectionApp.Views;

public partial class ProfileView : UserControl
{
    ProfileViewModel? profile;
    bool updatingSelection;

    public ProfileView()
    {
        InitializeComponent();
        // SelectedItems is read-only in DataGrid. Bridge the whole selection, not its last focused row.
        PileGrid.Loaded += (_, _) => Observe(PileGrid.DataContext as ProfileViewModel);
        PileGrid.Unloaded += (_, _) => Observe(null);
        PileGrid.DataContextChanged += (_, _) =>
        {
            if (PileGrid.IsLoaded) Observe(PileGrid.DataContext as ProfileViewModel);
        };
        PileGrid.SelectionChanged += (_, _) =>
        {
            if (!updatingSelection) profile?.SelectPileRows(PileGrid.SelectedItems.Cast<PileRowViewModel>().ToList());
        };
    }

    void Observe(ProfileViewModel? value)
    {
        if (profile is not null) profile.PropertyChanged -= SelectionChanged;
        profile = value;
        if (profile is not null) profile.PropertyChanged += SelectionChanged;
        SyncGrid();
    }

    void SelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProfileViewModel.SelectedPiles)) SyncGrid();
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
