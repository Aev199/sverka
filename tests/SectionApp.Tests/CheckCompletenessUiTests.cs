using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SectionApp.ViewModels;
using SectionApp.Views;
using SectionCalc;
using Xunit;

public class CheckCompletenessUiTests
{
    [AvaloniaFact]
    public async Task SkippedQIsVisibleAndCannotBeAdopted()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var window = new MainWindow { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var p = SectionProject.Example(SectionKind.Pile);
            p.Conditions.Eccentricity = EccentricityMode.InLoads;
            p.Conditions.ShearCheck = p.Conditions.ShearModelConfirmed = true;
            foreach (var load in p.Loads) load.My = 40;
            p.Selection.PileCountMin = p.Selection.PileCountMax = 12;
            p.Selection.Diameters = [25];
            vm.Load(p);
            await vm.CheckCommand.ExecuteAsync(null);
            Assert.True(vm.HasResult, vm.InputErrors);
            Assert.True(vm.VerdictWarn, vm.VerdictText);
            Assert.Contains("двухосном", vm.GoverningText);
            Assert.Contains(vm.SummaryRows, x => x.Title.Contains("на Q") && x.Status.Contains("неприменимо"));
            await vm.SelectCommand.ExecuteAsync(null);
            var candidate = Assert.Single(vm.SelectionRows);
            Assert.False(candidate.IsBest);
            Assert.False(candidate.CanApply);
            Assert.Contains("на Q", candidate.Governing);
            Assert.DoesNotContain("Минимальное", vm.SelectionSummary);
        }
        finally { window.Close(); }
    }
}
