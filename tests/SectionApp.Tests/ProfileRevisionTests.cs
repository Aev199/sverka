using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
}
