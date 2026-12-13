using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SectionApp.Views;
using SectionApp.ViewModels;
using SectionCalc.Profile;
using Xunit;

public class ProfileRevisionTests
{
    static ProfileViewModel Example(out MainViewModel vm)
    {
        vm = new MainViewModel { AutoCalc = false };
        vm.SetWallCommand.Execute(null);
        vm.ShowProfileCommand.Execute(null);
        var model = new PlaxisExport
        {
            Info = new() { UnitForce = "kN", UnitLength = "m", Version = "22.01", Title = "Ревизия" },
            Objects = [new() { Id = 0, Kind = "Plate", Name = "Plate_1" }],
            Phases = [new() { Id = 1, Name = "Phase_1" }],
            Columns = ["x", "y", "n", "m", "q"],
            Data = [new() { Object = 0, Phase = 1, Nodes = [[5, 0, 0, 0, 0], [5, -2, -50, 10, 5], [5, -6, -150, 30, 5]] }],
        };
        var p = vm.Profile;
        p.UseExport(model);
        p.ModeIndex = 1;
        p.StationStep = "3";
        return p;
    }

    [AvaloniaFact]
    public async Task WidthChangeRequiresAnotherConfirmationAndDoesNotAcceptOldDialog()
    {
        var p = Example(out var vm);
        var answer = new TaskCompletionSource<bool>();
        p.ConfirmForces = _ => answer.Task;
        var work = p.CalculateCommand.ExecuteAsync(null);
        vm.WallWidth = "2000";
        answer.SetResult(true);
        await work;
        Assert.False(p.Confirmed);
        Assert.False(p.HasResult);
        Assert.Contains("Данные изменились во время сверки", p.Errors);
    }

    [AvaloniaFact]
    public async Task StepChangeWhileWorkingCannotCommitThePriorStations()
    {
        var p = Example(out _);
        p.Confirm();
        var work = p.CalculateCommand.ExecuteAsync(null);
        Assert.True(p.IsBusy);
        p.StationStep = "2";
        await work;
        Assert.False(p.HasResult);
        Assert.Empty(p.Stations);
        Assert.Contains("Данные изменились во время расчёта", p.Errors);
    }
    [AvaloniaFact]
    public void WrongScenarioCanBeCorrectedWithoutReopeningTheFile()
    {
        var p = Example(out var vm);
        var w = new MainWindow { Width = 1180, Height = 720, DataContext = vm };
        w.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var selector = w.GetVisualDescendants().OfType<ComboBox>()
                .Single(c => AutomationProperties.GetName(c) == "Сценарий геометрии");
            p.ScenarioIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.True(selector.IsEffectivelyVisible);
            Assert.NotEmpty(p.Errors);
            p.ScenarioIndex = 0;
            Assert.Empty(p.Errors);
            Assert.NotNull(p.Chart);
            p.TypeCount = "2";
            Assert.Contains("запрошено: 2", p.TypeCountStatus);
            Assert.Equal("Пересобрать: 2", p.RegroupText);
        }
        finally { w.Close(); }
    }

    // Use the real Open JSON button and file stream; only the OS chooser is substituted.
    public class OpenDialog : DispatchProxy
    {
        public IReadOnlyList<IStorageFile> Files { get; set; } = [];
        protected override object Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == nameof(IStorageProvider.OpenFilePickerAsync)
                ? Task.FromResult(Files) : throw new NotSupportedException(method?.Name);
    }

    [AvaloniaFact]
    public async Task EmptyForceImportKeepsConfirmedProfileAndPendingSelection()
    {
        var p = Example(out var vm);
        var w = new MainWindow { DataContext = vm, Width = 1093, Height = 614 };
        var path = Path.Combine(Path.GetTempPath(), $"profile-{Guid.NewGuid():N}.json");
        try
        {
            w.Show();
            p.Confirm();
            await p.CalculateCommand.ExecuteAsync(null);
            Assert.True(p.HasResult, p.Errors);
            var result = p.Result;
            var chart = p.Chart;
            var original = p.ProjectJson();
            p.EditSourceCommand.Execute(null);
            p.AdoptImportCatalog(new PlaxisCatalog { Phases = [new() { Id = 2, Name = "Phase_2" }] }, fromInput: true);
            var draft = Assert.Single(p.ImportPhases);
            draft.Selected = true;
            Dispatcher.UIThread.RunJobs();
            var picker = DispatchProxy.Create<IStorageProvider, OpenDialog>();
            int attempts = 0;
            p.Storage = () => { attempts++; return picker; };
            await File.WriteAllTextAsync(path, original);
            using var file = await w.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            ((OpenDialog)picker).Files = [file];
            var empty = ProfileProject.Deserialize(original);
            empty.Source!.Data[0].Nodes.Clear();
            var noNodes = JsonSerializer.Serialize(empty.Source);
            empty.Source.Data.Clear();
            async Task OpenJson(string json)
            {
                await File.WriteAllTextAsync(path, json);
                int previous = attempts;
                var open = w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == p.OpenExportCommand);
                Assert.True(open.IsEffectivelyVisible && open.IsEffectivelyEnabled);
                var pt = open.TranslatePoint(new Point(open.Bounds.Width / 2, open.Bounds.Height / 2), w)!.Value;
                w.MouseMove(pt);
                w.MouseDown(pt, MouseButton.Left);
                w.MouseUp(pt, MouseButton.Left);
                Assert.Equal(previous + 1, attempts);
                await p.OpenExportCommand.ExecutionTask!;
                Dispatcher.UIThread.RunJobs();
            }
            foreach (var json in new[] { noNodes, JsonSerializer.Serialize(empty.Source), empty.Serialize() })
            {
                await OpenJson(json);
                Assert.True(p.Confirmed && p.HasResult && p.EditingSource, $"{p.Status} / {p.Errors}");
                Assert.Equal("Файл не открыт", p.Status);
                Assert.Contains("нет узлов с усилиями", p.Errors);
                Assert.Same(result, p.Result);
                Assert.Same(chart, p.Chart);
                Assert.Equal(original, p.ProjectJson());
                Assert.Same(draft, Assert.Single(p.ImportPhases));
                Assert.True(draft.Selected);
            }

            // An empty series alongside actual nodes must not block a fresh import or bypass rechecking.
            var mixed = ProfileProject.Deserialize(original).Source!;
            mixed.Data.Insert(0, new PlaxisSeries { Object = 0, Phase = 1 });
            await OpenJson(JsonSerializer.Serialize(mixed));
            Assert.Empty(p.Errors);
            Assert.False(p.EditingSource);
            Assert.False(p.Confirmed);
            Assert.NotNull(p.Chart);
        }
        finally { w.Close(); File.Delete(path); }
    }
}
