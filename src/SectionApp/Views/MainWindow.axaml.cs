using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using SectionApp.ViewModels;

namespace SectionApp.Views;

public partial class MainWindow : Window
{
    internal void ApplyWorkspace(WorkspaceLayout layout)
    {
        var value = layout.Sanitized();
        SectionWorkspace.ColumnDefinitions[0].Width = new GridLength(value.Left, GridUnitType.Star);
        SectionWorkspace.ColumnDefinitions[2].Width = new GridLength(value.Center, GridUnitType.Star);
        SectionWorkspace.ColumnDefinitions[4].Width = new GridLength(value.Right, GridUnitType.Star);
    }

    internal void ResetWorkspace() => ApplyWorkspace(WorkspaceLayout.Default);

    bool compact;
    bool showCompactSketch;
    double sketchWidth = 330;
    bool confirmCloseInFlight;
    bool allowDraftClose;

    public MainWindow()
    {
        InitializeComponent();
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => ToggleMaximize();
        CloseButton.Click += (_, _) => Close();
        TitleBar.PointerPressed += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<Button>() is not null) return;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximize();
            else BeginMoveDrag(e);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty || e.Property == OffScreenMarginProperty) UpdateWindowChrome();
        };
        UpdateWindowChrome();
        var layout = WorkspaceLayoutStore.Default;
        var saved = layout.Read();
        ApplyWorkspace(saved);
        InputDivider.DoubleTapped += (_, _) => ResetWorkspace();
        ResultDivider.DoubleTapped += (_, _) => ResetWorkspace();
        SizeChanged += (_, _) => UpdateCompactLayout();
        Opened += (_, _) => UpdateCompactLayout();
        Closed += (_, _) =>
        {
            if (!compact)
                layout.Write(new WorkspaceLayout(SectionWorkspace.ColumnDefinitions[0].ActualWidth,
                    SectionWorkspace.ColumnDefinitions[2].ActualWidth, SectionWorkspace.ColumnDefinitions[4].ActualWidth));
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (DataContext is not MainViewModel { IsSectionMode: true } ||
                !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            Control? target = e.Key switch { Key.D1 => InputScroll, Key.D2 => LoadsGrid, Key.D3 => SectionResults, _ => null };
            if (target is null) return;
            target.Focus(); target.BringIntoView(); e.Handled = true;
        }, RoutingStrategies.Tunnel);
        Closing += async (_, args) =>
        {
            if (allowDraftClose || DataContext is not MainViewModel vm || !vm.Profile.CageEditsPending) return;
            args.Cancel = true;
            if (confirmCloseInFlight) return;
            confirmCloseInFlight = true;
            try
            {
                bool discard = await new ConfirmWindow("Несохранённые зоны", "В профиле есть несохранённые правки зон. Закрыть окно и отбросить их?",
                    "Закрыть без применения", "Вернуться к правкам").ShowDialog<bool>(this);
                if (discard) { allowDraftClose = true; Close(); }
            }
            finally { confirmCloseInFlight = false; }
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            vm.Storage = () => StorageProvider;
            vm.Profile.Storage = () => StorageProvider;
            vm.Profile.ConfirmForces = text => new ConfirmWindow("Усилия PLAXIS", text, "Да, совпадают", "Нет, проверить").ShowDialog<bool>(this);
            vm.ClipboardText = async () => Clipboard is { } c ? await c.TryGetTextAsync() : null;
            // γf and kдл per row only when the rows differ or on demand: the columns are not in the visual tree.
            void Columns()
            {
                foreach (var column in LoadsGrid.Columns.Where(c => c.Header is "γf" or "kдл")) column.IsVisible = vm.ShowFactorColumns;
            }
            Columns();
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.ShowFactorColumns)) Columns(); };
        };
        // Outside cell editing: Ctrl+V pastes rows from Excel, Delete removes the selected row.
        LoadsGrid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (DataContext is not MainViewModel vm || e.Source is TextBox) return;
            if (e.Key == Key.V && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { vm.PasteLoadsCommand.Execute(null); e.Handled = true; }
            else if (e.Key == Key.Delete) { vm.RemoveLoadCommand.Execute(null); e.Handled = true; }
        }, RoutingStrategies.Bubble);
    }
    void ToggleMaximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void UpdateWindowChrome()
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootDock.Margin = maximized ? OffScreenMargin : new Thickness(0);
        MaximizeIcon.Data = Geometry.Parse(maximized ? "M2,0 H10 V8 H8 M0,2 H8 V10 H0 Z" : "M0,0 H9 V9 H0 Z");
        string label = maximized ? "Восстановить" : "Развернуть";
        ToolTip.SetTip(MaximizeButton, label);
        AutomationProperties.SetName(MaximizeButton, label);
    }

    void ToggleSketchPane(object? sender, RoutedEventArgs e)
    {
        showCompactSketch = !showCompactSketch;
        UpdateCompactLayout();
    }

    void UpdateCompactLayout()
    {
        bool narrow = Bounds.Width > 0 && Bounds.Width < 1180;
        var column = SectionWorkspace.ColumnDefinitions[4];
        if (!compact && !narrow) return;
        if (!compact && narrow && column.ActualWidth > 0) sketchWidth = column.ActualWidth;
        if (compact && !narrow) showCompactSketch = false;
        compact = narrow;
        bool visible = !compact || showCompactSketch;
        column.MinWidth = visible ? 270 : 0;
        column.Width = visible ? new GridLength(sketchWidth, GridUnitType.Star) : new GridLength(0);
        SectionWorkspace.ColumnDefinitions[3].Width = visible ? new GridLength(6) : new GridLength(0);
        SketchPane.IsVisible = visible;
        ResultDivider.IsVisible = visible;
        ToggleSketch.IsVisible = compact;
        ToggleSketch.Content = showCompactSketch ? "Скрыть эскиз" : "Показать эскиз";
    }
}
