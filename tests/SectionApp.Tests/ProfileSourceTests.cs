using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SectionApp.ViewModels;
using SectionApp.Views;
using SectionCalc.Profile;
using Xunit;

public class ProfileSourceTests
{
    static PlaxisCatalog Catalog(string title = "Проект") => new()
    {
        Info = new() { Title = title },
        Phases = [.. Enumerable.Range(1, 6).Select(i => new PlaxisPhase { Id = i, Name = $"Phase_{i}" }),
            new() { Id = 7, Name = "Safety", CalcType = "Safety" }],
        Objects = [new() { Id = 1, Name = "Plate_1", Kind = "Plate" }],
    };

    [AvaloniaFact]
    public void CompactSourcePickerKeepsTheNextActionVisibleAndDraftsSeparate()
    {
        var vm = new MainViewModel { AutoCalc = false };
        var w = new MainWindow { Width = 1093, Height = 614, DataContext = vm };
        w.ResetWorkspace();
        w.Show();
        try
        {
            var p = vm.Profile;
            IEnumerable<T> Visible<T>() where T : Control =>
                w.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
            Button Button(string label) => Visible<Button>().Single(c => c.Content as string == label);
            Point Center(Control c)
            {
                var top = c.TranslatePoint(new Point(0, 0), w)!.Value;
                Assert.True(top.Y >= 0 && top.Y + c.Bounds.Height <= w.ClientSize.Height);
                Assert.All(c.GetVisualAncestors().OfType<ScrollViewer>(), scroll =>
                {
                    var y = c.TranslatePoint(new Point(0, 0), scroll)!.Value.Y;
                    Assert.True(y >= 0 && y + c.Bounds.Height <= scroll.Viewport.Height);
                });
                return new(top.X + c.Bounds.Width / 2, top.Y + c.Bounds.Height / 2);
            }
            void Click(Control c)
            {
                var pt = Center(c);
                w.MouseMove(pt);
                w.MouseDown(pt, MouseButton.Left);
                w.MouseUp(pt, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            Dispatcher.UIThread.RunJobs();
            Click(Button("Эпюры PLAXIS"));
            Center(Button("Открыть JSON…"));
            Assert.Same(p.LoadInputPhasesCommand, Button("Получить список фаз").Command);
            p.AdoptImportCatalog(Catalog(), fromInput: true);
            Dispatcher.UIThread.RunJobs();
            var phases = Visible<CheckBox>().Where(c => c.DataContext is ImportPhaseRowViewModel).ToArray();
            Assert.Equal(6, phases.Length);
            Assert.False(Button("Загрузить усилия").IsEffectivelyEnabled);
            Click(phases[^1]);
            Assert.True(Button("Загрузить усилия").IsEffectivelyEnabled);
            Assert.Contains("1 из 6", p.ImportPhasesText);
            Click(Button("Output"));
            Assert.False(p.HasCatalog);
            Assert.Same(p.ConnectCommand, Button("Получить фазы и элементы").Command);
            p.AdoptImportCatalog(Catalog(), fromInput: false);
            Dispatcher.UIThread.RunJobs();
            Assert.All(p.ImportPhases, row => Assert.False(row.Selected));
            Click(Button("все"));
            Assert.False(Button("Загрузить усилия").IsEffectivelyEnabled);
            Click(Visible<CheckBox>().Single(c => c.DataContext is PlaxisObjectViewModel));
            var load = Button("Загрузить усилия");
            Center(load);
            Assert.Same(p.LoadForcesCommand, load.Command);
            Assert.True(load.IsEffectivelyEnabled);
            Click(Button("Input"));
            Assert.Same(p.LoadSelectionCommand, Button("Загрузить усилия").Command);
            Assert.Equal(6, Assert.Single(p.ImportPhases, row => row.Selected).Phase.Id);
            Assert.Empty(p.Objects);

            p.UseExport(new PlaxisExport
            {
                Info = new() { UnitForce = "kN", UnitLength = "m" }, Columns = PlaxisExport.PhaseColumns.ToList(),
                Objects = [new() { Id = 0, Name = "Plate_1", Kind = "Plate" }],
                Phases = [new() { Id = 1, Name = "Phase_1" }],
                Data = [new() { Object = 0, Phase = 1, Nodes = [[0, 0, -10, 10, 0], [0, -5, -20, 5, 0]] }],
            });
            Dispatcher.UIThread.RunJobs();
            Assert.False(p.Confirmed);
            Assert.DoesNotContain(Visible<CheckBox>(), c => c.DataContext is ImportPhaseRowViewModel);
            Assert.Single(Visible<CheckBox>(), c => c.DataContext is PhaseRowViewModel);
            p.Phases[0].KindIndex = 1;
            p.Confirm();
            var saved = p.ProjectJson();
            Click(Button("Изменить"));
            Assert.DoesNotContain(Visible<CheckBox>(), c => c.DataContext is PhaseRowViewModel);
            Click(Button("ни одной"));
            Click(Button("Назад"));
            Assert.Equal(saved, p.ProjectJson());
            Assert.True(p.Confirmed);
            Assert.Equal(1, p.Phases[0].KindIndex);
            p.Phases[0].KindIndex = 0;
            Assert.False(p.Confirmed);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void ConnectionChoiceIsLocalToItsOwnWindow()
    {
        var a = new MainViewModel { AutoCalc = false };
        var b = new MainViewModel { AutoCalc = false };
        var first = new MainWindow { DataContext = a };
        var second = new MainWindow { DataContext = b };
        try
        {
            first.Show();
            second.Show();
            a.ShowProfileCommand.Execute(null);
            b.ShowProfileCommand.Execute(null);
            first.UpdateLayout();
            second.UpdateLayout();
            static RadioButton Choice(MainWindow w, string source) => w.GetVisualDescendants()
                .OfType<RadioButton>().Single(x => Equals(x.Content, source));

            var output = Choice(first, "Output");
            output.Command!.Execute(output.CommandParameter);
            first.UpdateLayout();
            second.UpdateLayout();
            Assert.True(a.Profile.ShowOutputDirect);
            Assert.True(output.IsChecked);
            Assert.False(b.Profile.ShowOutputDirect);
            Assert.True(Choice(second, "Input").IsChecked);
        }
        finally { second.Close(); first.Close(); }
    }

    [AvaloniaFact]
    public void InputDiscoveryDoesNotRetargetAnExplicitOutputDraft()
    {
        var p = new MainViewModel { AutoCalc = false }.Profile;
        Assert.Equal(10002, p.SuggestOutputPort(10002)); // First Input: populate Output as before.
        Assert.Equal("10002", p.Port);
        p.ShowOutputDirect = true;
        p.AdoptImportCatalog(Catalog(), fromInput: false); // User connected without editing the port.
        p.ImportPhases[2].Selected = p.Objects[0].Selected = true;
        p.ShowOutputDirect = false;
        Assert.Null(p.SuggestOutputPort(10008)); // No Output port passed to SaveSettings either.
        Assert.Equal("10002", p.Port);
        p.ShowOutputDirect = true;
        Assert.True(p.CanReadForces);
        Assert.Equal(3, Assert.Single(p.ImportPhases, row => row.Selected).Phase.Id);
        Assert.True(p.Objects[0].Selected);

        var manual = new MainViewModel { AutoCalc = false }.Profile;
        manual.ShowOutputDirect = true;
        manual.Port = manual.Port == "10007" ? "10006" : "10007";
        var edited = manual.Port;
        manual.ShowOutputDirect = false;
        Assert.Null(manual.SuggestOutputPort(10008)); // Typed but not yet connected.
        Assert.Equal(edited, manual.Port);
    }

    [AvaloniaFact]
    public void RefreshOnlyReusesMatchingModelPhaseAndObject()
    {
        var p = new MainViewModel { AutoCalc = false }.Profile;
        p.Port = "10002";
        p.ShowOutputDirect = true;
        p.AdoptImportCatalog(Catalog(), fromInput: false);
        p.ImportPhases[0].Selected = p.Objects[0].Selected = true;
        p.AdoptImportCatalog(Catalog(), fromInput: false);
        Assert.True(p.CanReadForces);
        p.Port = "10003";
        Assert.False(p.HasCatalog);
        Assert.False(p.CanReadForces);
        p.Port = "10002";
        Assert.True(p.CanReadForces);
        var changed = Catalog();
        changed.Phases[0].Title = "Другая стадия";
        changed.Objects[0].Name = "Plate_2";
        p.AdoptImportCatalog(changed, fromInput: false);
        Assert.False(p.Objects[0].Selected);
        Assert.False(p.ImportPhases[0].Selected);
        p.ImportPhases[0].Selected = p.Objects[0].Selected = true;
        changed.Info = new() { Title = "Другой проект" };
        p.AdoptImportCatalog(changed, fromInput: false);
        Assert.False(p.CanReadForces);
        Assert.False(p.ImportPhases[0].Selected);
        Assert.False(p.Objects[0].Selected);
    }
}
