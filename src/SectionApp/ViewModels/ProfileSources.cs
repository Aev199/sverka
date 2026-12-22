using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SectionCalc.Profile;

namespace SectionApp.ViewModels;

public partial class ProfileViewModel
{
    // A catalogue is a draft for the next read, not part of the project. Keep Input and
    // Output separate even when ports, object numbers and phase names happen to coincide.
    sealed record ImportDraft(string Endpoint, PlaxisInfo Info,
        List<ImportPhaseRowViewModel> Phases, List<PlaxisObjectViewModel> Objects);

    ImportDraft? inputDraft, outputDraft;
    ImportDraft? CurrentDraft => (ShowOutputDirect ? outputDraft : inputDraft) is { } draft
        && draft.Endpoint == ImportEndpoint(!ShowOutputDirect) ? draft : null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EditSourceText), nameof(ShowPhaseAssignments))] bool editingSource = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSource), nameof(AssignmentHint), nameof(ShowEmptyState), nameof(ShowWorkArea), nameof(ShowConfirmBanner), nameof(ActiveSummaryText))] string sourceSummary = "";
    [ObservableProperty] string sourceCaption = "", sourceWarnings = "";
    public bool HasSource => SourceSummary.Length > 0;
    public string EditSourceText => EditingSource ? "Назад" : "Изменить";
    public bool ShowPhaseAssignments => HasPhases && !EditingSource;

    public string AssignmentHint => HasSource ? "Вернитесь к расчёту" : "После загрузки";

    [RelayCommand(CanExecute = nameof(CanRun))]
    void EditSource() => EditingSource = !EditingSource;

    // A radio unchecks its sibling during layout. Update the model only from an
    // explicit choice, never from the other radio's unchecked notification.
    [RelayCommand(CanExecute = nameof(CanRun))]
    void SelectConnection(string? source)
    {
        if (source is "Input" or "Output") ShowOutputDirect = source == "Output";
    }

    public IReadOnlyList<ImportPhaseRowViewModel> ImportPhases => CurrentDraft?.Phases ?? [];
    public IReadOnlyList<PlaxisObjectViewModel> Objects => CurrentDraft?.Objects ?? [];
    public bool HasCatalog => CurrentDraft is not null;
    public bool HasImportPhases => ImportPhases.Count > 0;
    public bool HasObjects => Objects.Count > 0;
    public bool CanReadForces => ImportPhases.Any(p => p.Selected) && (!ShowOutputDirect || Objects.Any(o => o.Selected));
    public string ImportPhasesText => !HasCatalog ? (ShowOutputDirect ? "Открытый Output" : "Выделение в Input")
        : !HasImportPhases ? "Нет доступных фаз" : $"Фазы: {ImportPhases.Count(p => p.Selected)} из {ImportPhases.Count}";
    public string ImportObjectsText => $"Элементы: {Objects.Count(o => o.Selected)} из {Objects.Count}";
    public string CatalogTitle => CurrentDraft is { } draft ? $"Каталог: {draft.Info.Title ?? "PLAXIS"}" : "Усилия не загружены";
    public IAsyncRelayCommand ReadCatalogCommand => ShowOutputDirect ? ConnectCommand : LoadInputPhasesCommand;
    public IAsyncRelayCommand ReadForcesCommand => ShowOutputDirect ? LoadForcesCommand : LoadSelectionCommand;
    public string ReadForcesHint => ShowOutputDirect
        ? "Отметьте фазы и элементы одной вертикали в Output"
        : "Выделите в Input стену или сваи. Будут прочитаны усилия только отмеченных фаз.";
    public string ReadCatalogText => HasCatalog ? "Обновить"
        : ShowOutputDirect ? "Получить фазы и элементы" : "Получить список фаз";

    partial void OnInputPortChanged(string value) { if (!ShowOutputDirect) RefreshCatalog(); }
    bool outputPortEdited;
    partial void OnPortChanged(string value)
    {
        if (!ShowOutputDirect) return;
        outputPortEdited = true;
        RefreshCatalog();
    }

    // Input can discover an Output on another port. Do not retarget the manual
    // connection or overwrite its saved setting (null tells SaveSettings to leave it alone).
    internal int? SuggestOutputPort(int? discovered)
    {
        if (discovered is not int port || outputPortEdited || outputDraft is not null) return null;
        Port = port.ToString(CultureInfo.InvariantCulture);
        return port;
    }

    partial void OnPythonPathChanged(string value) => RefreshCatalog();
    partial void OnShowOutputDirectChanged(bool value) => RefreshCatalog();

    void RefreshCatalog()
    {
        OnPropertyChanged(nameof(ImportPhases));
        OnPropertyChanged(nameof(Objects));
        OnPropertyChanged(nameof(HasCatalog));
        OnPropertyChanged(nameof(HasImportPhases));
        OnPropertyChanged(nameof(HasObjects));
        OnPropertyChanged(nameof(CatalogTitle));
        OnPropertyChanged(nameof(ReadCatalogText));
        RefreshSelection();
    }

    void RefreshSelection()
    {
        OnPropertyChanged(nameof(ImportPhasesText));
        OnPropertyChanged(nameof(ImportObjectsText));
        OnPropertyChanged(nameof(CanReadForces));
    }

    bool selectingAll;
    void DraftSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!selectingAll) RefreshSelection();
    }

    [RelayCommand]
    void AllImportPhases(string? on)
    {
        selectingAll = true;
        try { foreach (var phase in ImportPhases) phase.Selected = on != "0"; }
        finally { selectingAll = false; RefreshSelection(); }
    }

    string ImportEndpoint(bool fromInput) => PythonPath + "|" + (fromInput ? InputPort : Port);

    void CheckImportEndpoint(bool fromInput, string endpoint, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ShowOutputDirect == fromInput || ImportEndpoint(fromInput) != endpoint)
            throw new InvalidOperationException("Подключение изменено — получите список фаз заново");
    }

    internal void AdoptImportCatalog(PlaxisCatalog value, bool fromInput)
    {
        string endpoint = ImportEndpoint(fromInput);
        var previous = fromInput ? inputDraft : outputDraft;
        bool same = previous is not null && previous.Endpoint == endpoint
            && previous.Info.Title == value.Info.Title && previous.Info.Dimension == value.Info.Dimension;
        // Id or name alone is not a persistent identity across models.
        static (int, string, string?, string?) PhaseKey(PlaxisPhase p) => (p.Id, p.Name, p.Title, p.CalcType);
        static (int, string, string) ObjectKey(PlaxisObject o) => (o.Id, o.Name, o.Kind);
        var phases = same ? previous!.Phases.Where(p => p.Selected).Select(p => PhaseKey(p.Phase)).ToHashSet() : [];
        var objects = same ? previous!.Objects.Where(o => o.Selected).Select(o => ObjectKey(o.Object)).ToHashSet() : [];
        var draft = new ImportDraft(endpoint, value.Info, [], []);
        foreach (var phase in value.Phases.Where(p => !string.Equals(p.CalcType, "Safety", StringComparison.OrdinalIgnoreCase)))
        {
            var row = new ImportPhaseRowViewModel(phase) { Selected = phases.Contains(PhaseKey(phase)) };
            row.PropertyChanged += DraftSelectionChanged;
            draft.Phases.Add(row);
        }
        if (!fromInput)
            foreach (var item in value.Objects)
            {
                var row = new PlaxisObjectViewModel(item) { Selected = objects.Contains(ObjectKey(item)) };
                row.PropertyChanged += DraftSelectionChanged;
                draft.Objects.Add(row);
            }
        if (fromInput) inputDraft = draft;
        else outputDraft = draft;
        RefreshCatalog();
    }
}
