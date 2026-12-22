using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SectionApp.Controls;
using SectionApp.ViewModels;
using SectionApp.Views;
using SectionCalc.Profile;
using Xunit;

public class PileTransferTests
{
    static void Click(Window window, Control control, Point? point = null)
    {
        Assert.True(control.IsEffectivelyEnabled && control.IsEffectivelyVisible);
        var at = control.TranslatePoint(point ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        Assert.True(new Rect(window.ClientSize).Contains(at), $"Off-screen control: {at}");
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task PileMovesNeedAnExplicitDestinationAndFollowRenumberedTypes()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "examples", "profile")))
            root = root.Parent;
        var demo = File.ReadAllText(Path.Combine(root!.FullName, "examples", "profile", "pile-group-3d.plaxis.json"));
        var vm = new MainViewModel { AutoCalc = false };
        vm.SetPileCommand.Execute(null);
        var window = new MainWindow { DataContext = vm, Width = 1093, Height = 614 };
        window.ResetWorkspace();
        window.Show();
        try
        {
            vm.ShowProfileCommand.Execute(null);
            var p = vm.Profile;
            p.ModeIndex = 1;
            p.UseExport(PlaxisBridge.Parse(demo));
            p.StationStep = "9";
            var project = ProfileProject.Deserialize(p.ProjectJson());
            var demands = PileTyping.ForCheck(project);
            project.PileTypes = demands.Piles.Select(m => PileTyping.GivenType(demands, [m.Pile])).ToList();
            p.Open(project);
            p.Confirm();
            await p.CalculateCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(p.HasTyping, p.Errors);
            Assert.Equal(4, p.Types.Count);
            var calculate = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                b => b.IsEffectivelyVisible && b.Command == p.CalculateCommand);
            Assert.Equal("Проверить все типы", calculate.Content);
            var plan = window.GetVisualDescendants().OfType<PilePlan>().Single();
            // On a short screen the complete sketch must fit beside the same-height pile plan.
            var sketch = window.GetVisualDescendants().OfType<Image>().Single(i => i.IsEffectivelyVisible && i.Source == p.StationSketch);
            Assert.InRange(sketch.Bounds.Height, 1, plan.Bounds.Height);
            var card = sketch.GetVisualAncestors().OfType<DockPanel>().First();
            var bottom = sketch.TranslatePoint(new Point(0, sketch.Bounds.Height), card)!.Value.Y;
            Assert.InRange(bottom, 1, card.Bounds.Height);
            var move = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == p.MovePilesCommand);
            var quick = window.GetVisualDescendants().OfType<ListBox>().Single(b => AutomationProperties.GetName(b) == "Целевой тип");
            var extra = window.GetVisualDescendants().OfType<ComboBox>().Single(b => AutomationProperties.GetName(b) == "Другие целевые типы");
            ListBoxItem Target(string type) => quick.GetVisualDescendants().OfType<ListBoxItem>().Single(i => Equals(i.Content, type));
            Assert.False(move.IsEffectivelyVisible);
            Assert.False(p.MovePilesCommand.CanExecute(null));

            // The four demo piles lie on one line. One click selects the leftmost pile.
            Click(window, plan, new Point(28, plan.Bounds.Height / 2));
            Assert.Equal(0, Assert.Single(p.SelectedPiles));
            Assert.False(move.IsEffectivelyEnabled);
            Assert.True(extra.IsEffectivelyVisible);
            Assert.Equal("Т4", Assert.Single(extra.Items));
            var before = p.Typing;
            extra.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Перенести в Т4", move.Content);
            Click(window, Target("Т3"));
            Assert.Equal(-1, extra.SelectedIndex);
            Assert.Same(before, p.Typing);
            Assert.Equal("Перенести в Т3", move.Content);
            Click(window, move);
            await p.MovePilesCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(p.Errors);
            Assert.Equal(3, p.Types.Count);
            Assert.Equal(2, p.SelectedTypeNumber); // T1 disappeared; the destination T3 is now T2.
            Assert.Equal(new[] { 0, 2 }, p.SelectedType!.Type.Members.Select(m => m.Pile).Order());
            Assert.Equal(0, Assert.Single(plan.SelectedPiles));
            Assert.False(extra.IsEffectivelyVisible);
            Assert.False(move.IsEffectivelyEnabled);

            Click(window, window.GetVisualDescendants().OfType<TabItem>().Single(t => t.Header?.ToString() == "Сваи"));
            var grid = window.GetVisualDescendants().OfType<DataGrid>().Single(g => ReferenceEquals(g.ItemsSource, p.PileRows));
            var row = grid.GetVisualDescendants().OfType<DataGridRow>().First();
            Click(window, row);
            Assert.Equal(1, Assert.Single(p.SelectedPiles));
            Click(window, Target("Т3"));
            Assert.Equal("Перенести в Т3", move.Content);
            Click(window, move);
            await p.MovePilesCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(p.Errors);
            Assert.Equal(2, p.Types.Count);
            Assert.Equal(2, p.SelectedTypeNumber);
            Assert.Equal(new[] { 1, 3 }, p.SelectedType!.Type.Members.Select(m => m.Pile).Order());
            Assert.Equal(1, Assert.Single(grid.SelectedItems.Cast<PileRowViewModel>()).Pile.Pile);
            Assert.Equal(1, Assert.Single(plan.SelectedPiles));
            Click(window, Target("Т2"));
            Assert.False(move.IsEffectivelyEnabled); // Already in this type.
        }
        finally { window.Close(); }
    }
}
