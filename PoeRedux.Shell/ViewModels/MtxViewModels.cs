using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PoeRedux.Patches;
using PoeRedux.Services;
using System.Collections.ObjectModel;

namespace PoeRedux.ViewModels;

public sealed partial class MtxCategoryViewModel : ObservableObject
{
    private readonly Mtx _patch;
    private readonly Action<string> _onToggled;

    public MtxCategoryViewModel(Mtx patch, MtxCategory category, Action<string> onToggled)
    {
        _patch = patch;
        Id = category.Id;
        Name = category.Name;
        _onToggled = onToggled;
    }

    public string Id { get; }
    public string Name { get; }

    public bool IsEnabled
    {
        get => _patch.IsCategoryEnabled(Id);
        set
        {
            if (IsEnabled == value)
                return;
            _patch.SetCategoryEnabled(Id, value);
            OnPropertyChanged();
            _onToggled(Id);
        }
    }

    public void Refresh() => OnPropertyChanged(nameof(IsEnabled));
}

public sealed partial class MtxViewModel : FoldersViewModel
{
    public MtxViewModel(Mtx patch, Func<string?> gamePath) : base(patch, gamePath)
    {
        Patch = patch;
        Categories = Mtx.Categories
            .Select(c => new MtxCategoryViewModel(patch, c, OnCategoryToggled))
            .ToList();
    }

    public new Mtx Patch { get; }
    public IReadOnlyList<MtxCategoryViewModel> Categories { get; }

    public bool IsSoftMode
    {
        get => Patch.Mode == MtxStripMode.Soft;
        set
        {
            if (!value || Patch.Mode == MtxStripMode.Soft)
                return;
            Patch.Mode = MtxStripMode.Soft;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsFullMode));
            NotifyChanged();
        }
    }

    public bool IsFullMode
    {
        get => Patch.Mode == MtxStripMode.Full;
        set
        {
            if (!value || Patch.Mode == MtxStripMode.Full)
                return;
            Patch.Mode = MtxStripMode.Full;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSoftMode));
            NotifyChanged();
        }
    }

    public bool MuteSounds
    {
        get => Patch.MuteSounds;
        set
        {
            if (Patch.MuteSounds == value)
                return;
            Patch.MuteSounds = value;
            OnPropertyChanged();
            NotifyChanged();
        }
    }

    public override string Summary
    {
        get
        {
            var enabled = Mtx.Categories.Count(c => Patch.IsCategoryEnabled(c.Id));
            var mode = Patch.Mode == MtxStripMode.Full ? "Full" : "Soft";
            return Patch.MuteSounds
                ? $"{mode}, muted, {enabled}/{Mtx.Categories.Count}"
                : $"{mode}, {enabled}/{Mtx.Categories.Count} categories";
        }
    }

    private void OnCategoryToggled(string id)
    {
        if (id == "portals")
            SyncKept();
        NotifyChanged();
    }

    public override void Reload()
    {
        SyncKept();
        OnPropertyChanged(nameof(IsSoftMode));
        OnPropertyChanged(nameof(IsFullMode));
        OnPropertyChanged(nameof(MuteSounds));
        foreach (var cat in Categories)
            cat.Refresh();
    }
}

public sealed record SkillSwapEntryViewModel(string SourceKey, string SkillName, string VariantName, string TargetKey);

public sealed partial class MtxSwapViewModel : SettingsViewModel
{
    private readonly Func<string?> _gamePath;
    private MtxCatalog? _catalog;
    private string? _loadedFor;
    private bool _syncingPortal;

    public MtxSwapViewModel(MtxSwap patch, Func<string?> gamePath) : base(patch)
    {
        Patch = patch;
        _gamePath = gamePath;
        Reload();
    }

    public new MtxSwap Patch { get; }

    public ObservableCollection<PortalMtxOption> FilteredPortals { get; } = [];
    public ObservableCollection<SkillSwapGroup> AvailableSkills { get; } = [];
    public ObservableCollection<SkillMtxVariant> AvailableVariants { get; } = [];
    public ObservableCollection<SkillSwapEntryViewModel> ActiveSkillSwaps { get; } = [];
    public ObservableCollection<MtxFileSwap> ActiveCustomSwaps { get; } = [];
    public ObservableCollection<string> BaseEffectSuggestions { get; } = [];
    public ObservableCollection<string> MtxPathSuggestions { get; } = [];

    [ObservableProperty] public partial bool IsLoadingCatalog { get; set; }
    [ObservableProperty] public partial string? CatalogNote { get; set; } = "Select a valid PoE 1 game file above to browse portals and skill MTX.";
    [ObservableProperty] public partial string PortalSearch { get; set; } = "";
    [ObservableProperty] public partial PortalMtxOption? SelectedPortal { get; set; }

    [ObservableProperty] public partial SkillSwapGroup? SelectedSkillGroup { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSkillSwapCommand))]
    public partial SkillMtxVariant? SelectedSkillVariant { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomSwapCommand))]
    public partial string NewSourcePath { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomSwapCommand))]
    public partial string NewTargetPath { get; set; } = "";

    public bool HasSelectedPortal => !string.IsNullOrWhiteSpace(Patch.SelectedPortalAo);

    public string SelectedPortalDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Patch.SelectedPortalAo))
                return "Default portal (unchanged)";
            var match = _catalog?.Portals.FirstOrDefault(p => p.AoPath.Equals(Patch.SelectedPortalAo, StringComparison.OrdinalIgnoreCase));
            return match is not null ? $"{match.Name} ({match.AoPath})" : Patch.SelectedPortalAo;
        }
    }

    public override string Summary
    {
        get
        {
            var count = (HasSelectedPortal ? 1 : 0) + Patch.SkillSwaps.Count + Patch.CustomSwaps.Count;
            return count switch
            {
                0 => "None",
                1 => "1 swap",
                _ => $"{count} swaps",
            };
        }
    }

    partial void OnPortalSearchChanged(string value) => RefreshPortalList();

    partial void OnSelectedPortalChanged(PortalMtxOption? value)
    {
        if (_syncingPortal || value is null)
            return;
        if (string.Equals(Patch.SelectedPortalAo, value.AoPath, StringComparison.OrdinalIgnoreCase))
            return;
        Patch.SelectedPortalAo = value.AoPath;
        OnPropertyChanged(nameof(HasSelectedPortal));
        OnPropertyChanged(nameof(SelectedPortalDisplay));
        NotifyChanged();
    }

    partial void OnSelectedSkillGroupChanged(SkillSwapGroup? value)
    {
        AvailableVariants.Clear();
        if (value is null)
        {
            SelectedSkillVariant = null;
            return;
        }
        foreach (var variant in value.Variants)
            AvailableVariants.Add(variant);

        if (Patch.SkillSwaps.TryGetValue(value.SourceKey, out var configuredTarget))
            SelectedSkillVariant = value.Variants.FirstOrDefault(v => v.TargetKey.Equals(configuredTarget, StringComparison.OrdinalIgnoreCase))
                ?? value.Variants.FirstOrDefault();
        else
            SelectedSkillVariant = value.Variants.FirstOrDefault();
    }

    [RelayCommand]
    private void ClearPortal()
    {
        if (!HasSelectedPortal)
            return;
        _syncingPortal = true;
        try
        {
            Patch.SelectedPortalAo = null;
            SelectedPortal = null;
        }
        finally
        {
            _syncingPortal = false;
        }
        OnPropertyChanged(nameof(HasSelectedPortal));
        OnPropertyChanged(nameof(SelectedPortalDisplay));
        NotifyChanged();
    }

    private bool CanAddSkillSwap() => SelectedSkillGroup is not null && SelectedSkillVariant is not null;

    [RelayCommand(CanExecute = nameof(CanAddSkillSwap))]
    private void AddSkillSwap()
    {
        if (SelectedSkillGroup is null || SelectedSkillVariant is null)
            return;
        Patch.SkillSwaps[SelectedSkillGroup.SourceKey] = SelectedSkillVariant.TargetKey;
        RefreshSkillSwaps();
        NotifyChanged();
    }

    [RelayCommand]
    private void RemoveSkillSwap(SkillSwapEntryViewModel entry)
    {
        if (Patch.SkillSwaps.Remove(entry.SourceKey))
        {
            RefreshSkillSwaps();
            NotifyChanged();
        }
    }

    private static string NormalizeGamePath(string path) => path.Trim().Replace('\\', '/').ToLowerInvariant();

    private bool CanAddCustomSwap()
    {
        var src = NormalizeGamePath(NewSourcePath);
        var dst = NormalizeGamePath(NewTargetPath);
        return src.Length > 0
            && dst.Length > 0
            && !string.Equals(src, dst, StringComparison.Ordinal)
            && !Patch.CustomSwaps.Any(s => string.Equals(s.SourcePath, src, StringComparison.Ordinal));
    }

    [RelayCommand(CanExecute = nameof(CanAddCustomSwap))]
    private void AddCustomSwap()
    {
        var src = NormalizeGamePath(NewSourcePath);
        var dst = NormalizeGamePath(NewTargetPath);
        Patch.CustomSwaps.Add(new MtxFileSwap(src, dst));
        NewSourcePath = "";
        NewTargetPath = "";
        RefreshCustomSwaps();
        NotifyChanged();
    }

    [RelayCommand]
    private void RemoveCustomSwap(MtxFileSwap entry)
    {
        if (Patch.CustomSwaps.Remove(entry))
        {
            RefreshCustomSwaps();
            NotifyChanged();
        }
    }

    public override void Reload()
    {
        SyncSelectedPortal();
        OnPropertyChanged(nameof(HasSelectedPortal));
        OnPropertyChanged(nameof(SelectedPortalDisplay));
        RefreshSkillSwaps();
        RefreshCustomSwaps();
    }

    public async Task LoadCatalogAsync()
    {
        var path = _gamePath();
        if (path is null)
        {
            CatalogNote = "Select a valid PoE 1 game file above to browse portals and skill MTX.";
            return;
        }
        if (path == _loadedFor || IsLoadingCatalog)
            return;

        IsLoadingCatalog = true;
        CatalogNote = "Scanning GGPK for portals, skill effects and timelines…";
        try
        {
            var catalog = await Task.Run(() => MtxCatalog.Load(path));
            _catalog = catalog;
            _loadedFor = path;

            BaseEffectSuggestions.Clear();
            foreach (var p in catalog.BaseEffectPaths)
                BaseEffectSuggestions.Add(p);

            MtxPathSuggestions.Clear();
            foreach (var p in catalog.MtxPaths)
                MtxPathSuggestions.Add(p);

            AvailableSkills.Clear();
            foreach (var skill in catalog.Skills)
                AvailableSkills.Add(skill);
            SelectedSkillGroup = AvailableSkills.FirstOrDefault();

            RefreshPortalList();
            Reload();
            CatalogNote = $"{catalog.Portals.Count} portals, {catalog.Skills.Count} swappable skills detected.";
        }
        catch (Exception e)
        {
            CatalogNote = "Could not scan MTX catalog: " + e.Message;
        }
        finally
        {
            IsLoadingCatalog = false;
        }
    }

    private void RefreshPortalList()
    {
        _syncingPortal = true;
        try
        {
            FilteredPortals.Clear();
            if (_catalog is null)
                return;
            var q = PortalSearch.Trim();
            foreach (var portal in _catalog.Portals)
            {
                if (q.Length == 0
                    || portal.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || portal.AoPath.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    FilteredPortals.Add(portal);
                }
            }
            SyncSelectedPortal();
        }
        finally
        {
            _syncingPortal = false;
        }
    }

    private void SyncSelectedPortal()
    {
        _syncingPortal = true;
        try
        {
            var ao = Patch.SelectedPortalAo;
            SelectedPortal = ao is null
                ? null
                : FilteredPortals.FirstOrDefault(p => p.AoPath.Equals(ao, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _syncingPortal = false;
        }
    }

    private void RefreshSkillSwaps()
    {
        ActiveSkillSwaps.Clear();
        foreach (var (sourceKey, targetKey) in Patch.SkillSwaps.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var group = _catalog?.Skills.FirstOrDefault(s => s.SourceKey.Equals(sourceKey, StringComparison.Ordinal));
            var skillName = group?.DisplayName ?? sourceKey;
            var variantName = group?.Variants.FirstOrDefault(v => v.TargetKey.Equals(targetKey, StringComparison.OrdinalIgnoreCase))?.Name
                ?? Path.GetFileNameWithoutExtension(targetKey.TrimEnd('/'));
            ActiveSkillSwaps.Add(new SkillSwapEntryViewModel(sourceKey, skillName, variantName, targetKey));
        }
    }

    private void RefreshCustomSwaps()
    {
        ActiveCustomSwaps.Clear();
        foreach (var swap in Patch.CustomSwaps)
            ActiveCustomSwaps.Add(swap);
    }
}
