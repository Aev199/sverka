using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SectionApp.Controls;
using SectionApp.Views;
using SectionApp.ViewModels;
using SectionCalc;
using Xunit;

public class SectionAuditTests
{
    [AvaloniaFact]
    public void ForcePasteSeparatesNumericIdsAndRejectsWholeInvalidBatch()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var original = vm.Loads.Count;
        Assert.Equal(1, vm.PasteText("7\t−1200\t210\t0\t100\t1,2\t0,6"));
        var actual = vm.Loads[^1];
        Assert.Equal("7", actual.Name);
        Assert.Equal("-1200", actual.N);
        Assert.Equal("100", actual.Q);
        Assert.Equal("1,2", actual.LoadFactor);
        Assert.Equal("0,6", actual.SustainedShare);
        Assert.Equal(0, vm.PasteText("№\tN\tMx\tMy\tQ\n8\t-1\t2\t3\t4\n9\t-1\tошибка\t3\t4"));
        Assert.Equal(original + 1, vm.Loads.Count);
        Assert.Contains("строка 3, столбец 3", vm.StatusText);
        Assert.Equal(0, vm.PasteText("8\t-1\t2\t3\t4"));
        Assert.Contains("неоднозначного", vm.StatusText);
        Assert.Equal(1, vm.PasteText("N\tMx\tMy\tQ\tγf\tkдл\n-2\t0\t0\t3\t1,1\t0,9"));
        Assert.Equal("-2", vm.Loads[^1].N);
    }

    [AvaloniaFact]
    public async Task GeometryPasteAndModeChangesDoNotSilentlyRewriteInput()
    {
        var vm = new MainViewModel { AutoCalc = false };
        vm.SetArrangementCommand.Execute("1");
        Assert.NotEmpty(vm.Bars);
        vm.Bars[0].D = "18";
        vm.SetArrangementCommand.Execute("0");
        vm.SetArrangementCommand.Execute("1");
        Assert.Equal("18", vm.Bars[0].D);
        var savedBars = vm.Bars.ToArray();
        vm.ClipboardText = () => Task.FromResult<string?>("x\ty\tØ\n0\t0\t20\n50\t50\t???");
        await vm.PasteBarsCommand.ExecuteAsync(null);
        Assert.Equal(savedBars, vm.Bars);
        Assert.Contains("строка 3, столбец 3", vm.StatusText);
        vm.ShapeIndex = vm.ShapeOptions.ToList().FindIndex(s => s.Kind == ShapeKind.Polygon);
        var savedVertices = vm.Vertices.ToArray();
        vm.ClipboardText = () => Task.FromResult<string?>("x\ty\n0\t0\n600\t0\n600\tbad\n0\t700");
        await vm.PasteVerticesCommand.ExecuteAsync(null);
        Assert.Equal(savedVertices, vm.Vertices);
        Assert.Contains("строка 4, столбец 2", vm.StatusText);
    }

    [AvaloniaFact]
    public async Task InflightResultCannotEraseInvalidInputOrReturnToFresh()
    {
        var vm = new MainViewModel { AutoCalc = false };
        vm.SetPileCommand.Execute(null);
        await vm.CheckCommand.ExecuteAsync(null);
        Assert.True(vm.HasResult);
        var pending = vm.CheckCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        vm.PileDiameter = "bad-number";
        await pending;
        Assert.True(vm.ResultIsStale);
        Assert.Contains("введите число", vm.InputErrors);
        Assert.Equal("bad-number", vm.PileDiameter);
        await vm.ExportReportCommand.ExecuteAsync(null);
        Assert.Contains("введите число", vm.InputErrors);
    }
    [AvaloniaFact]
    public void CompactWindowKeepsAvailableWidthAndNamesControls()
    {
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = new MainViewModel { AutoCalc = false } };
        w.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1093, w.Width);
            Assert.Equal(614, w.Height);
            Assert.False(w.FindControl<ScrollViewer>("SketchPane")!.IsVisible);
            Assert.True(w.FindControl<Button>("ToggleSketch")!.IsVisible);
            var group = w.GetVisualDescendants().OfType<Group>().First(g => Equals(g.Header, "СЕЧЕНИЕ"));
            var title = group.GetVisualDescendants().OfType<ToggleButton>().First(t => Equals(t.Content, "СЕЧЕНИЕ"));
            Assert.Contains(w.GetVisualDescendants().OfType<TextBox>(), t => AutomationProperties.GetName(t) == "b, мм");
            Assert.True(title.Focus());
            w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.False(group.IsExpanded);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task EnterOnFreshConfirmationChoosesTheSafeAction()
    {
        var owner = new Window();
        owner.Show();
        var confirmation = new ConfirmWindow("Сверка", "Данные для сверки", "Да", "Нет, проверить");
        try
        {
            var answer = confirmation.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            confirmation.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.False(await answer.WaitAsync(TimeSpan.FromSeconds(2)));
        }
        finally { confirmation.Close(); owner.Close(); }
    }
}
