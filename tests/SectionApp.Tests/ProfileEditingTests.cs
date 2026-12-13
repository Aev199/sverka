using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SectionApp.Controls;
using SectionApp.ViewModels;
using SectionApp.Views;
using SectionCalc.Profile;
using Xunit;

public class ProfileEditingTests
{
    static PlaxisExport Demo(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "examples", "profile")))
            root = root.Parent;
        return PlaxisBridge.Parse(File.ReadAllText(Path.Combine(root!.FullName, "examples", "profile", name + ".plaxis.json")));
    }

    static (MainWindow, MainViewModel, ProfileViewModel) Open()
    {
        var vm = new MainViewModel { AutoCalc = false };
        vm.SetPileCommand.Execute(null);
        var window = new MainWindow { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();
        vm.ShowProfileCommand.Execute(null);
        var p = vm.Profile;
        p.ModeIndex = 1; // Check is deliberately selected BEFORE the 3D file arrives.
        p.UseExport(Demo("pile-group-3d"));
        p.StationStep = "9";
        p.Confirm();
        Dispatcher.UIThread.RunJobs();
        return (window, vm, p);
    }

    [AvaloniaFact]
    public async Task ShiftSelectionAndPlanMoveTheSamePilesAsHighlighted()
    {
        var (window, _, p) = Open();
        try
        {
            await p.CalculateCommand.ExecuteAsync(null);
            Assert.True(p.HasTyping, p.Errors);
            Dispatcher.UIThread.RunJobs();
            var tab = window.GetVisualDescendants().OfType<TabItem>().Single(t => t.Header?.ToString() == "Сваи");
            tab.IsSelected = true;
            Dispatcher.UIThread.RunJobs();
            var grid = window.GetVisualDescendants().OfType<DataGrid>()
                .Single(g => ReferenceEquals(g.ItemsSource, p.PileRows));
            var plan = window.GetVisualDescendants().OfType<PilePlan>().Single();
            int[] Selected() => grid.SelectedItems.Cast<PileRowViewModel>().Select(row => row.Pile.Pile).Order().ToArray();
            var first = grid.GetVisualDescendants().OfType<DataGridRow>().First();
            var pt = first.TranslatePoint(new Point(first.Bounds.Width / 2, first.Bounds.Height / 2), window)!.Value;
            window.MouseMove(pt);
            window.MouseDown(pt, MouseButton.Left);
            window.MouseUp(pt, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            var ids = Selected();
            Assert.Equal(2, ids.Length);
            Assert.Equal(ids, p.SelectedPiles.Order());
            Assert.Equal(ids, plan.SelectedPiles.Order());
            Assert.Equal("Выбрано свай: 2", p.SelectionText);
            await p.NewTypeCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(p.Errors);
            Assert.Equal(ids, p.Types[1].Type.Members.Select(m => m.Pile).Order());
            Assert.Equal(ids, Selected()); // Refreshed rows, same identities.

            // The plan also owns a multi-selection. Replacing it must clear the old highlighted rows.
            var others = p.Types[0].Type.Members.Select(m => m.Pile).Order().ToArray();
            plan.SetCurrentValue(PilePlan.SelectedPilesProperty, others);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(others, Selected());
            p.TargetIndex = 1;
            await p.MovePilesCommand.ExecuteAsync(null);
            Assert.Empty(p.Errors);
            Assert.Equal(4, Assert.Single(p.Types).Count);
            Assert.Equal(others, Selected());
            plan.SetCurrentValue(PilePlan.SelectedPilesProperty, Array.Empty<int>());
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(Selected());
            Assert.Empty(p.SelectedPiles);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PendingZonesSurviveChangesOfTypeOpenImportAndRecalculation()
    {
        var (window, _, p) = Open();
        try
        {
            await p.CalculateCommand.ExecuteAsync(null);
            p.SelectedPiles = [1];
            await p.NewTypeCommand.ExecuteAsync(null);
            p.SelectedTypeNumber = 2;
            var saved = ProfileProject.Deserialize(p.ProjectJson());
            p.CageZones[0].Count = "11";
            p.SelectedTypeNumber = 1;
            Assert.False(p.DiscardCageCommand.CanExecute(null));
            Assert.Contains("Т2", p.PendingText);
            p.Storage = () => throw new InvalidOperationException("Do not start a picker with pending edits.");
            await p.OpenExportCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            await p.LoadSelectionCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            await p.LoadForcesCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            await p.SaveProjectCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            await p.ExportRevitCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            p.Open(saved);
            p.UseExport(Demo("svg-demo"));
            Assert.True(p.CageEditsPending);
            Assert.True(p.HasTyping);
            p.ModeIndex = 2;
            await p.RegroupCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            Assert.Equal(2, ProfileProject.Deserialize(p.ProjectJson()).PileTypes.Count);
            p.ModeIndex = 0;
            await p.CalculateCommand.ExecuteAsync(null);
            Assert.Contains("Т2", p.Errors);
            p.ModeIndex = 1;
            p.SelectedTypeNumber = 2;
            Assert.Equal("11", p.CageZones[0].Count);
            Assert.True(p.DiscardCageCommand.CanExecute(null));
            var checkedTypes = p.Typing;
            var zone = p.CageZones[0];
            string pitch = zone.Pitch;
            zone.Pitch = "?";
            await p.ApplyCageCommand.ExecuteAsync(null);
            Assert.Contains("Т2, зона 1, «Шаг спирали»", p.Errors);
            Assert.True(p.CageEditsPending);
            Assert.Equal("?", p.CageZones[0].Pitch);
            Assert.Same(checkedTypes, p.Typing);
            zone.Pitch = pitch;
            await p.ApplyCageCommand.ExecuteAsync(null);
            Assert.Empty(p.Errors);
            Assert.False(p.CageEditsPending);
            Assert.Contains("Т2", p.Status);
            Assert.DoesNotContain("не изменялась", p.Status);
            Assert.Equal(11, ProfileProject.Deserialize(p.ProjectJson()).PileTypes[1].Zones[0].Bars.Count);
            p.CageZones[0].Count = "15";
            p.DiscardCageCommand.Execute(null);
            Assert.False(p.CageEditsPending);
            Assert.Equal("11", p.CageZones[0].Count);
            p.Open(saved);
            Assert.False(p.HasTyping);
            Assert.True(p.ShowSettings);
            Assert.Empty(p.SelectedPiles);
            Assert.Empty(p.CageZones);
        }
        finally { window.Close(); }
    }

    // Only the native save dialog is substituted. The first choice writes an actual file.
    public class SaveDialog : DispatchProxy
    {
        public IStorageFile? Choice { get; set; }
        protected override object Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IStorageProvider.SaveFilePickerAsync)
                ? Task.FromResult(Choice) : throw new NotSupportedException(method?.Name);
    }

    [AvaloniaFact]
    public async Task CancellingSecondCsvExportReplacesPreviousSuccessAndKeepsSelection()
    {
        var (window, _, p) = Open();
        var path = Path.GetTempFileName();
        try
        {
            await p.CalculateCommand.ExecuteAsync(null);
            Assert.True(p.HasTyping, p.Errors);
            p.SelectedPiles = [0, 1];
            var result = p.Typing;
            var picker = DispatchProxy.Create<IStorageProvider, SaveDialog>();
            p.Storage = () => picker;
            using var file = await window.StorageProvider.TryGetFileFromPathAsync(path);
            ((SaveDialog)picker).Choice = file;
            await p.ExportRevitCommand.ExecuteAsync(null);
            Assert.Equal($"Сохранено: {Path.GetFileName(path)}", p.Status);
            var data = File.ReadAllBytes(path);
            Assert.NotEmpty(data);

            ((SaveDialog)picker).Choice = null;
            await p.ExportRevitCommand.ExecuteAsync(null);
            Assert.Equal("Сохранение отменено", p.Status);
            Assert.Empty(p.Errors);
            Assert.Equal(data, File.ReadAllBytes(path));
            Assert.Same(result, p.Typing);
            Assert.Equal(new[] { 0, 1 }, p.SelectedPiles);
            Assert.True(p.Confirmed);
        }
        finally { window.Close(); File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task ExportLabelFollowsSourceInCheckModeAndInvalidSectionCannotBeSaved()
    {
        var (window, vm, p) = Open();
        try
        {
            var export = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == p.ExportRevitCommand);
            Assert.Contains("CSV", export.Content?.ToString());
            Assert.DoesNotContain("Revit", export.Content?.ToString());
            await p.ExportRevitCommand.ExecuteAsync(null);
            Assert.Contains("проверк", p.Errors);
            p.UseExport(Demo("svg-demo"));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Revit", export.Content?.ToString());
            Assert.Contains("JSON", export.Content?.ToString());
            var before = p.ProjectJson();
            vm.WallWidth = "abc";
            p.Storage = () => throw new InvalidOperationException("Invalid section must not reach the picker.");
            await p.SaveProjectCommand.ExecuteAsync(null);
            Assert.Contains("Сечение", p.Errors);
            Assert.DoesNotContain("Сохранено", p.Status);
            Assert.Equal(before, p.ProjectJson());
        }
        finally { window.Close(); }
    }
}
