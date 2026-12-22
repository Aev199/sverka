using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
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
    public async Task PastedForcesAndFactorsKeepPrecisionThroughSavingAndOpening()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        var path = Path.GetTempFileName();
        try
        {
            w.Show();
            vm.ClearLoadsCommand.Execute(null);
            await w.Clipboard!.SetTextAsync("N\tMx\tMy\tQ\tγf\tkдл\n−1250,16667\t0,0004\t12.34567\t-0.0002\t1,15265\t0,66666667");
            async Task Press(CommunityToolkit.Mvvm.Input.IAsyncRelayCommand command)
            {
                var button = w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == command);
                Assert.True(button.IsEffectivelyVisible && button.Focus());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                await command.ExecutionTask!;
                Dispatcher.UIThread.RunJobs();
            }
            void CheckValues(SectionProject project)
            {
                var row = Assert.Single(project.Loads);
                Assert.Equal(new[] { -1250.16667, 0.0004, 12.34567, -0.0002, 1.15265, 0.66666667 },
                    new[] { row.N, row.Mx, row.My, row.Q, row.LoadFactor, row.SustainedShare });
            }

            await Press(vm.PasteLoadsCommand);
            Assert.Single(vm.Loads);
            await Press(vm.CheckCommand);
            Assert.True(vm.HasResult, vm.InputErrors);
            CheckValues(vm.TryBuild(out _)!);
            Assert.Equal("1,15265", vm.CommonLoadFactor);
            Assert.Equal("0,66666667", vm.CommonSustained);

            using var file = await w.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            var save = DispatchProxy.Create<IStorageProvider, ProfileEditingTests.SaveDialog>();
            ((ProfileEditingTests.SaveDialog)save).Choice = file;
            vm.Storage = () => save;
            await Press(vm.SaveCommand);
            CheckValues(ProjectStore.Load(path));
            vm.ClearLoadsCommand.Execute(null);
            var open = DispatchProxy.Create<IStorageProvider, ProfileRevisionTests.OpenDialog>();
            ((ProfileRevisionTests.OpenDialog)open).Files = [file];
            vm.Storage = () => open;
            await Press(vm.OpenCommand);
            CheckValues(vm.TryBuild(out _)!);

            // These factors used to round to the same common values. Exponents are legal inputs.
            await w.Clipboard.SetTextAsync("N\tMx\tMy\tQ\tγf\tkдл\n-1200\t-3,125e-7\t1.25E-08\t0\t1.15266\t0.66666668");
            await Press(vm.PasteLoadsCommand);
            Assert.True(vm.ShowFactorColumns);
            Assert.Empty(vm.CommonLoadFactor);
            Assert.Empty(vm.CommonSustained);
            var rows = vm.TryBuild(out _)!.Loads;
            Assert.Equal(new[] { 1.15265, 1.15266 }, rows.Select(row => row.LoadFactor));
            Assert.Equal(new[] { 0.66666667, 0.66666668 }, rows.Select(row => row.SustainedShare));
            Assert.Equal(-3.125e-7, rows[1].Mx);
            Assert.Equal(1.25e-8, rows[1].My);
        }
        finally { w.Close(); File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task OpeningForeignJsonKeepsTheCheckedSectionAndReportAvailable()
    {
        var vm = new MainViewModel { AutoCalc = false, Title = "Секция 17" };
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        var path = Path.Combine(Path.GetTempPath(), $"section-{Guid.NewGuid():N}.json");
        try
        {
            w.Show();
            await vm.CheckCommand.ExecuteAsync(null);
            Assert.True(vm.HasResult, vm.InputErrors);
            var loads = vm.Loads.ToArray();
            var rows = vm.SummaryRows.ToArray();
            var picker = DispatchProxy.Create<IStorageProvider, ProfileRevisionTests.OpenDialog>();
            await File.WriteAllTextAsync(path, "{}");
            using var file = await w.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            ((ProfileRevisionTests.OpenDialog)picker).Files = [file];
            vm.Storage = () => picker;
            var buttons = w.GetVisualDescendants().OfType<Button>();
            var open = buttons.Single(b => b.Command == vm.OpenCommand);
            var report = buttons.Single(b => b.Command == vm.ExportReportCommand);
            async Task Open(string json)
            {
                await File.WriteAllTextAsync(path, json);
                Assert.True(open.IsEffectivelyVisible && open.Focus());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                await vm.OpenCommand.ExecutionTask!;
                Dispatcher.UIThread.RunJobs();
            }
            void Unchanged()
            {
                Assert.True(vm.IsCustom && vm.Title == "Секция 17", $"{vm.StatusText}: {vm.Title}, {vm.Loads.Count} сочетаний");
                Assert.Equal(loads, vm.Loads.ToArray());
                Assert.Equal(rows, vm.SummaryRows.ToArray());
                Assert.True(vm.HasResult && !vm.ResultIsStale && report.IsEffectivelyEnabled);
                Assert.Contains("*.section.json", vm.StatusText);
                Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == vm.StatusText);
            }
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "examples", "profile")))
                root = root.Parent;
            string Example(string name) => File.ReadAllText(Path.Combine(root!.FullName, "examples", "profile", name));
            await Open(Example("svg-demo.plaxis.json"));
            Unchanged();
            vm.OpenRecentCommand.Execute(new RecentFile(path));
            Unchanged();
            await Open(Example("svg-demo.reinforcement.json"));
            Unchanged();
            await Open("{}");
            Unchanged();

            // Older files can omit fields filled by the section reader.
            foreach (var key in new[] { "Version", "Kind", "Loads" })
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(Example("bns-800.section.json"))!.AsObject();
                Assert.True(json.Remove(key));
                json["Title"] = key;
                await Open(json.ToJsonString());
                Assert.True(vm.IsPile && vm.Title == key, vm.StatusText);
            }
            await Open(Example("svg-600.section.json"));
            Assert.True(vm.IsWall && !vm.HasResult);
            Assert.NotEmpty(vm.Loads);
            await Open(Example("tavr-700.section.json"));
            Assert.True(vm.IsCustom && vm.Title != "Секция 17");
        }
        finally { w.Close(); File.Delete(path); }
    }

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
    public void DisclosuresDoNotChangeWhichChecksRunOrHowTheyStart()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        w.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.ShearCheck);
            Assert.False(vm.AutoCalc);
            var pitchField = w.GetVisualDescendants().OfType<Field>().First(f => Equals(f.Header, "Шаг, мм"));
            Assert.False(pitchField.IsEffectivelyVisible);
            vm.ShearCheck = true;
            vm.AutoCalc = true;
            string pitch = vm.ShearPitch;
            w.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.ShearConfirmed);
            var pitchBox = w.GetVisualDescendants().OfType<TextBox>().First(t => AutomationProperties.GetName(t) == "Шаг, мм");
            Assert.True(pitchBox.IsEffectivelyVisible);

            vm.InputTabIndex = 1;
            Dispatcher.UIThread.RunJobs();
            var element = w.FindControl<Group>("ElementOptions")!;
            var cracks = w.FindControl<Group>("CrackOptions")!;
            Assert.True(element.IsExpanded);
            Assert.True(cracks.IsExpanded);
            void Toggle(Group group)
            {
                var title = group.GetVisualDescendants().OfType<ToggleButton>().First(t => Equals(t.Content, group.Header));
                bool open = group.IsExpanded;
                Assert.True(title.Focus());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.NotEqual(open, group.IsExpanded);
            }

            Toggle(element);
            Toggle(cracks);
            Assert.True(vm.ShearCheck);
            Assert.True(vm.AutoCalc);
            Assert.True(vm.ShearConfirmed);
            Assert.Equal(pitch, vm.ShearPitch);
        }
        finally { vm.AutoCalc = false; w.Close(); }
    }

    [AvaloniaFact]
    public async Task CompactVerdictIsIndependentOfSketchAndNeverShowsStaleSuccess()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        w.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            IEnumerable<T> Visible<T>() where T : Control => w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            var run = Visible<Button>().Single(b => b.Command == vm.CheckCommand);
            var report = Visible<Button>().Single(b => b.Command == vm.ExportReportCommand);
            Assert.True(run.Focus());
            w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            await vm.CheckCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.VerdictOk, vm.InputErrors);
            Assert.False(w.FindControl<ScrollViewer>("SketchPane")!.IsVisible);
            Assert.Contains(Visible<Border>(), b => b.Classes.Contains("verdict") && b.Classes.Contains("ok"));
            Assert.Contains(Visible<TextBlock>(), t => t.Text == vm.GoverningText && t.Text.Contains("Не применять для выдачи КЖ"));
            Assert.True(report.IsEffectivelyEnabled);

            vm.CustomWidth = "bad";
            Dispatcher.UIThread.RunJobs();
            Assert.False(report.IsEffectivelyEnabled);
            Assert.Contains(Visible<TextBlock>(), t => t.Text == vm.InputErrors && t.Text.Contains("введите число"));
            Assert.DoesNotContain(Visible<Border>(), b => b.Classes.Contains("verdict") && b.Classes.Contains("ok"));
            vm.CustomWidth = "425";
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.ResultIsStale);
            Assert.Contains(Visible<TextBlock>(), t => t.Text?.Contains("Результат устарел") == true);
            Assert.DoesNotContain(Visible<Border>(), b => b.Classes.Contains("verdict") && b.Classes.Contains("ok"));
            Assert.True(report.IsEffectivelyEnabled); // ExportReport recalculates stale, valid inputs.
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public async Task CancellingSecondWordExportReplacesPreviousSuccessAndKeepsResult()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        var path = Path.GetTempFileName();
        try
        {
            w.Show();
            await vm.CheckCommand.ExecuteAsync(null);
            Assert.True(vm.HasResult, vm.InputErrors);
            var rows = vm.SummaryRows.ToArray();
            Assert.NotEmpty(rows);
            var picker = DispatchProxy.Create<IStorageProvider, ProfileEditingTests.SaveDialog>();
            vm.Storage = () => picker;
            using var file = await w.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            var report = w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.ExportReportCommand);

            async Task Export(IStorageFile? choice)
            {
                ((ProfileEditingTests.SaveDialog)picker).Choice = choice;
                Assert.True(report.IsEffectivelyEnabled && report.Focus());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                await vm.ExportReportCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(20));
                w.UpdateLayout();
            }

            await Export(file);
            Assert.Equal($"Отчёт сохранён: {file.Name}", vm.StatusText);
            var data = File.ReadAllBytes(path);
            Assert.NotEmpty(data);
            await Export(null);
            Assert.Equal("Сохранение отчёта отменено", vm.StatusText);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == vm.StatusText);
            Assert.Equal(data, File.ReadAllBytes(path));
            Assert.Equal(rows, vm.SummaryRows.ToArray());
            Assert.True(vm.HasResult && !vm.ResultIsStale && !vm.HasInputErrors);
            Assert.True(report.IsEffectivelyEnabled);
        }
        finally { w.Close(); File.Delete(path); }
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
