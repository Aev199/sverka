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
    public async Task ProfileShowsTheSameShearSettingsAsTheSectionAndCalculation()
    {
        var p = Example(out var vm);
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        w.Show();
        try
        {
            var controls = w.GetVisualDescendants();
            Button ButtonFor(System.Windows.Input.ICommand command) => controls.OfType<Button>().Single(b => b.Command == command);
            CheckBox Box(string label, object model) => controls.OfType<CheckBox>()
                .Single(b => b.DataContext == model && Equals(b.Content, label));
            void Press(Button button)
            {
                button.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                Assert.True(button.IsEffectivelyVisible && button.Focus(), button.Content?.ToString());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            void Enter(string label, string value)
            {
                var field = controls.OfType<TextBox>().Single(t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == label);
                field.BringIntoView();
                Assert.True(field.Focus());
                field.SelectAll();
                w.KeyTextInput(value);
                Dispatcher.UIThread.RunJobs();
            }

            const string confirm = "Конструктивные требования выполнены";
            Press(ButtonFor(vm.ShowSectionCommand));
            var section = Box("Проверять поперечную силу Q", vm);
            Press(section);
            Press(Box(confirm, vm));
            Enter("Шаг, мм", "175");
            Enter("Рабочих ветвей", "6");
            Assert.True(vm.ShearCheck && vm.ShearConfirmed);
            Press(ButtonFor(vm.ShowProfileCommand));
            p.Confirm();
            Press(ButtonFor(p.CalculateCommand));
            await p.CalculateCommand.ExecutionTask!;
            Assert.True(p.HasResult, p.Errors);
            var used = p.Result!.Project.Section.Conditions;
            Assert.True(used.ShearCheck && used.ShearModelConfirmed);
            Assert.Equal(175, used.ShearPitchMm);
            Assert.Equal(6, used.StirrupLegs);
            var profile = Box("Поперечная арматура (Q)", p);
            Assert.True(profile.IsChecked, $"Проверка Q: расчёт {used.ShearCheck}, флажок {profile.IsChecked}");
            Assert.True(Box(confirm, p).IsChecked);
            Assert.Contains(controls.OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.Contains("Шаг 175 мм, ветвей 6") == true);

            Press(Box(confirm, p));
            Assert.False(vm.ShearConfirmed);
            Assert.True(p.ResultIsStale);
            Press(ButtonFor(vm.ShowSectionCommand));
            Assert.False(Box(confirm, vm).IsChecked);
            Enter("Шаг, мм", "185");
            Enter("b, мм — ширина (вдоль стены)", "1825");
            Press(ButtonFor(vm.ShowProfileCommand));
            Assert.False(p.Confirmed);
            Assert.False(Box(confirm, p).IsChecked);
            Assert.Contains(controls.OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.Contains("Шаг 185 мм, ветвей 6") == true);
            Press(ButtonFor(vm.ShowSectionCommand));
            Press(section);
            Press(ButtonFor(vm.ShowProfileCommand));
            Assert.False(profile.IsChecked);
            Assert.False(Box(confirm, p).IsEffectivelyVisible);
        }
        finally { w.Close(); }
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
    public async Task ProtocolCapturesTheVisibleImportFailureWithoutLosingTheCheckedProfile()
    {
        var p = Example(out var vm);
        var w = new MainWindow { DataContext = vm, Width = 1093, Height = 614 };
        var input = Path.GetTempFileName();
        var path = Path.GetTempFileName();
        try
        {
            w.Show();
            async Task Press(CommunityToolkit.Mvvm.Input.IAsyncRelayCommand command)
            {
                var button = w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == command);
                Assert.True(button.IsEffectivelyVisible && button.Focus());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                await command.ExecutionTask!;
                Dispatcher.UIThread.RunJobs();
            }
            p.Confirm();
            await Press(p.CalculateCommand);
            Assert.True(p.HasResult, p.Errors);
            var result = p.Result;
            var original = p.ProjectJson();
            var empty = ProfileProject.Deserialize(original).Source!;
            empty.Data.Clear();
            await File.WriteAllTextAsync(input, JsonSerializer.Serialize(empty));
            using var source = await w.StorageProvider.TryGetFileFromPathAsync(input);
            Assert.NotNull(source);
            var open = DispatchProxy.Create<IStorageProvider, OpenDialog>();
            ((OpenDialog)open).Files = [source];
            p.Storage = () => open;
            p.EditSourceCommand.Execute(null);
            await Press(p.OpenExportCommand);
            var error = p.Errors;
            Assert.Contains("нет узлов с усилиями", error);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == error);

            using var file = await w.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            var save = DispatchProxy.Create<IStorageProvider, ProfileEditingTests.SaveDialog>();
            ((ProfileEditingTests.SaveDialog)save).Choice = file;
            p.Storage = () => save;
            await Press(p.SaveProtocolCommand);
            var data = File.ReadAllBytes(path);
            using var doc = JsonDocument.Parse(data);
            var protocol = doc.RootElement.GetProperty("Protocol");
            Assert.Equal("Файл не открыт", protocol.GetProperty("Status").GetString());
            Assert.Equal(error, protocol.GetProperty("Errors").GetString());
            Assert.True(protocol.GetProperty("HasResult").GetBoolean());
            Assert.False(protocol.GetProperty("ResultIsStale").GetBoolean());
            Assert.Equal(original, ProfileProject.Deserialize(File.ReadAllText(path)).Serialize());
            Assert.Equal(error, p.Errors);
            Assert.Contains("Сохранён протокол", p.Status);

            ((ProfileEditingTests.SaveDialog)save).Choice = null;
            await Press(p.SaveProtocolCommand);
            Assert.Equal("Сохранение протокола отменено", p.Status);
            Assert.Equal(error, p.Errors);
            Assert.Equal(data, File.ReadAllBytes(path));
            Assert.Equal(original, p.ProjectJson());
            Assert.Same(result, p.Result);
            Assert.True(p.Confirmed && !p.ResultIsStale);

            p.Storage = () => throw new IOException("Диалог недоступен");
            await Press(p.SaveProtocolCommand);
            Assert.Equal(error, p.Errors);
            Assert.Contains("Диалог недоступен", p.Status);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == p.Status);
            Assert.Equal(data, File.ReadAllBytes(path));
            p.Storage = () => save;
            ((ProfileEditingTests.SaveDialog)save).Choice = file;
            await Press(p.SaveProtocolCommand);
            Assert.Contains("Сохранён протокол", p.Status);
            using var retry = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.Equal(error, retry.RootElement.GetProperty("Protocol").GetProperty("Errors").GetString());

            // A changed profile needs a fresh snapshot, not the preceding import error.
            p.StationStep = "2";
            Assert.Empty(p.Errors);
            await Press(p.SaveProtocolCommand);
            using var changed = JsonDocument.Parse(File.ReadAllBytes(path));
            var updated = changed.RootElement.GetProperty("Protocol");
            Assert.Equal("", updated.GetProperty("Errors").GetString());
            Assert.True(updated.GetProperty("ResultIsStale").GetBoolean());
            Assert.Equal(2, ProfileProject.Deserialize(File.ReadAllText(path)).Settings.StationStepM);
        }
        finally { w.Close(); File.Delete(input); File.Delete(path); }
    }

    [AvaloniaTheory]
    [InlineData("Plate", "СВГ")]
    [InlineData("EmbeddedBeamRow", "БНС")]
    public async Task ChangingSourceWithInvalidStepCannotShowThePreviousDiagramAsCurrent(string kind, string section)
    {
        var p = Example(out var vm);
        var next = ProfileProject.Deserialize(p.ProjectJson()).Source!;
        next.Info.Title = "Новая модель";
        next.Objects[0].Kind = kind;
        next.Objects[0].Name = kind + "_2";
        next.Data[0].Nodes[^1][3] = 420;
        var first = ProfileProject.Deserialize(p.ProjectJson()).Source!;
        first.Mode = "envelope";
        first.Columns = PlaxisExport.EnvelopeColumns.ToList();
        first.Data[0].Nodes = [[5, 0, 0, 0, 0, 0, 0, 0], [5, -6, -150, 0, -25, 30, -5, 5]];
        p.UseExport(first);
        var w = new MainWindow { DataContext = vm, Width = 1093, Height = 614 };
        var path = Path.GetTempFileName();
        try
        {
            w.Show();
            void Press(System.Windows.Input.ICommand command)
            {
                var button = w.GetVisualDescendants().OfType<Button>().Single(b => b.Command == command);
                button.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                Assert.True(button.IsEffectivelyVisible && button.Focus());
                w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            void Step(string value)
            {
                var step = w.GetVisualDescendants().OfType<TextBox>().Single(t => AutomationProperties.GetName(t) == "Шаг сечений, м");
                step.BringIntoView();
                Assert.True(step.Focus());
                step.SelectAll();
                w.KeyTextInput(value);
                Dispatcher.UIThread.RunJobs();
            }
            p.Confirm();
            Press(p.CalculateCommand);
            await p.CalculateCommand.ExecutionTask!;
            Assert.True(p.HasResult, p.Errors);
            var original = p.Chart;
            Assert.NotNull(original);
            var image = w.GetVisualDescendants().OfType<Image>().Single(i => i.IsEffectivelyVisible && i.Source == original);
            Assert.NotEmpty(p.ZeroNText);
            Assert.Contains("СВГ", p.SectionText);
            Step("0");
            Assert.True(p.ResultIsStale && image.Classes.Contains("stale"));
            Assert.Same(original, image.Source);

            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(next));
            using var file = await w.StorageProvider.TryGetFileFromPathAsync(path);
            Assert.NotNull(file);
            var open = DispatchProxy.Create<IStorageProvider, OpenDialog>();
            ((OpenDialog)open).Files = [file];
            p.Storage = () => open;
            Press(p.EditSourceCommand);
            Press(p.OpenExportCommand);
            await p.OpenExportCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Новая модель", p.SourceCaption);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == p.SourceCaption);
            Assert.Contains("Шаг сечений", p.Errors);
            Assert.False(p.Confirmed || p.HasResult || p.ResultIsStale);
            Assert.True(image.Source is null, $"Источник: {p.SourceCaption}; прежний график: {image.Source == original}; "
                + $"виден: {image.IsEffectivelyVisible}; устарел: {image.Classes.Contains("stale")}; {p.SectionText}; {p.ZeroNText}");
            Assert.Empty(p.SectionText);
            Assert.Empty(p.ZeroNText);

            Step("3");
            Assert.Empty(p.Errors);
            Assert.NotNull(image.Source);
            Assert.NotSame(original, image.Source);
            Assert.Same(p.Chart, image.Source);
            Assert.Contains(section, p.SectionText);
            Assert.Contains("|M| ≤ 420", Assert.Single(p.Phases).Extremes);
            Assert.False(p.Confirmed || p.HasResult);
        }
        finally { w.Close(); File.Delete(path); }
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
