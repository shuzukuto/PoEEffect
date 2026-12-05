using Avalonia.Media.Imaging;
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

public sealed record PortalOptionItem(PortalMtxOption Option, Bitmap? Icon)
{
    public string Name => Option.Name;
    public string AoPath => Option.AoPath;
    public override string ToString() => Name;
}

public sealed record SkillVariantItem(SkillMtxVariant Variant, Bitmap? Icon)
{
    public string Name => Variant.Name;
    public string TargetKey => Variant.TargetKey;
    public override string ToString() => Name;
}

public sealed record SkillGroupItem(SkillSwapGroup Group, Bitmap? Icon, IReadOnlyList<SkillVariantItem> Variants)
{
    public string SourceKey => Group.SourceKey;
    public string DisplayName => Group.DisplayName;
    public override string ToString() => DisplayName;
}

public sealed record CharacterClassOption(string Code, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record BodyArmourItem(BodyArmourOption Option, Bitmap? Icon)
{
    public string Name => Option.Name;
    public string ClassCode => Option.ClassCode;
    public string AoPath => Option.AoPath;
    public override string ToString() => Name;
}

public sealed record BackAttachmentItem(string Name, string? AoPath, Bitmap? Icon)
{
    public override string ToString() => Name;
}

public sealed record SkillSwapEntryViewModel(string SourceKey, string SkillName, string VariantName, string TargetKey, Bitmap? Icon = null);

public sealed record GearSwapEntryViewModel(MtxGearSwap Raw, string SourceName, string SummaryText, Bitmap? Icon = null);

public sealed partial class MtxSwapViewModel : SettingsViewModel
{
    private static readonly BackAttachmentItem NoBackAttachment = new("None (No wings attached)", null, null);

    private readonly Func<string?> _gamePath;
    private readonly Dictionary<string, Bitmap> _bitmaps = new(StringComparer.Ordinal);
    private List<PortalOptionItem> _allPortals = [];
    private List<SkillGroupItem> _allSkills = [];
    private List<BodyArmourItem> _allBodyArmours = [];
    private List<BackAttachmentItem> _allBackAttachments = [NoBackAttachment];
    private MtxCatalog? _catalog;
    private string? _loadedFor;
    private bool _syncingPortal;
    private bool _disposed;

    public MtxSwapViewModel(MtxSwap patch, Func<string?> gamePath) : base(patch)
    {
        Patch = patch;
        _gamePath = gamePath;
        CharacterClasses = MtxCatalog.CharacterClasses
            .Select(c => new CharacterClassOption(c.Code, c.DisplayName))
            .ToList();
        SelectedClass = CharacterClasses[0];
        FilteredBackAttachments = _allBackAttachments;
        SelectedBackAttachment = NoBackAttachment;
        Reload();
    }

    public new MtxSwap Patch { get; }

    public IReadOnlyList<CharacterClassOption> CharacterClasses { get; }

    [ObservableProperty] public partial IReadOnlyList<PortalOptionItem> FilteredPortals { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SkillGroupItem> AvailableSkills { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SkillVariantItem> AvailableVariants { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<BodyArmourItem> FilteredSourceBodyArmours { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<BodyArmourItem> FilteredTargetBodyArmours { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<BackAttachmentItem> FilteredBackAttachments { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> BaseEffectSuggestions { get; set; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> MtxPathSuggestions { get; set; } = [];

    public ObservableCollection<SkillSwapEntryViewModel> ActiveSkillSwaps { get; } = [];
    public ObservableCollection<GearSwapEntryViewModel> ActiveGearSwaps { get; } = [];
    public ObservableCollection<MtxFileSwap> ActiveCustomSwaps { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCatalogCommand))]
    public partial bool IsLoadingCatalog { get; set; }

    [ObservableProperty] public partial string? CatalogNote { get; set; } = "Select a valid PoE 1 game file above to browse portals, skills and gear MTX.";
    [ObservableProperty] public partial string PortalSearch { get; set; } = "";
    [ObservableProperty] public partial PortalOptionItem? SelectedPortal { get; set; }

    [ObservableProperty] public partial string SkillSearch { get; set; } = "";
    [ObservableProperty] public partial SkillGroupItem? SelectedSkillGroup { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSkillSwapCommand))]
    public partial SkillVariantItem? SelectedSkillVariant { get; set; }

    [ObservableProperty] public partial CharacterClassOption? SelectedClass { get; set; }
    [ObservableProperty] public partial string SourceBodySearch { get; set; } = "";
    [ObservableProperty] public partial string TargetBodySearch { get; set; } = "";
    [ObservableProperty] public partial string WingsSearch { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGearSwapCommand))]
    public partial BodyArmourItem? SelectedSourceBody { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGearSwapCommand))]
    public partial BodyArmourItem? SelectedTargetBody { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGearSwapCommand))]
    public partial BackAttachmentItem? SelectedBackAttachment { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomSwapCommand))]
    public partial string NewSourcePath { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCustomSwapCommand))]
    public partial string NewTargetPath { get; set; } = "";

    public bool HasSelectedPortal => !string.IsNullOrWhiteSpace(Patch.SelectedPortalAo);

    public Bitmap? SelectedPortalIcon => ResolvePortalItem(Patch.SelectedPortalAo)?.Icon;
    public Bitmap? SelectedSkillIcon => SelectedSkillGroup?.Icon;
    public Bitmap? SelectedVariantIcon => SelectedSkillVariant?.Icon;
    public bool HasSkillPreview => SelectedSkillGroup is not null && SelectedSkillVariant is not null;

    public string SelectedPortalDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Patch.SelectedPortalAo))
                return "Default portal (unchanged)";
            if (ResolvePortalItem(Patch.SelectedPortalAo) is { } match)
                return match.Name;
            var dir = Path.GetFileName(Path.GetDirectoryName(Patch.SelectedPortalAo.TrimEnd('/')));
            return !string.IsNullOrWhiteSpace(dir) ? MtxCatalog.FormatName(dir) : Path.GetFileNameWithoutExtension(Patch.SelectedPortalAo);
        }
    }

    private PortalOptionItem? ResolvePortalItem(string? aoPath) =>
        string.IsNullOrWhiteSpace(aoPath)
            ? null
            : _allPortals.FirstOrDefault(p => p.AoPath.Equals(aoPath, StringComparison.OrdinalIgnoreCase));

    public override string Summary
    {
        get
        {
            var count = (HasSelectedPortal ? 1 : 0) + Patch.SkillSwaps.Count + Patch.GearSwaps.Count + Patch.CustomSwaps.Count;
            return count switch
            {
                0 => "None",
                1 => "1 swap",
                _ => $"{count} swaps",
            };
        }
    }

    partial void OnPortalSearchChanged(string value) => RefreshPortalList();
    partial void OnSkillSearchChanged(string value) => RefreshSkillList();
    partial void OnSelectedClassChanged(CharacterClassOption? value) => RefreshBodyArmourLists();
    partial void OnSourceBodySearchChanged(string value) => RefreshSourceBodyList();
    partial void OnTargetBodySearchChanged(string value) => RefreshTargetBodyList();
    partial void OnWingsSearchChanged(string value) => RefreshWingsList();

    partial void OnSelectedPortalChanged(PortalOptionItem? value)
    {
        if (_syncingPortal || value is null)
            return;
        if (string.Equals(Patch.SelectedPortalAo, value.AoPath, StringComparison.OrdinalIgnoreCase))
            return;
        Patch.SelectedPortalAo = value.AoPath;
        OnPropertyChanged(nameof(HasSelectedPortal));
        OnPropertyChanged(nameof(SelectedPortalIcon));
        OnPropertyChanged(nameof(SelectedPortalDisplay));
        NotifyChanged();
    }

    partial void OnSelectedSkillGroupChanged(SkillGroupItem? value)
    {
        OnPropertyChanged(nameof(SelectedSkillIcon));
        if (value is null)
        {
            AvailableVariants = [];
            SelectedSkillVariant = null;
            OnPropertyChanged(nameof(HasSkillPreview));
            return;
        }
        AvailableVariants = value.Variants;

        if (Patch.SkillSwaps.TryGetValue(value.SourceKey, out var configuredTarget))
            SelectedSkillVariant = value.Variants.FirstOrDefault(v => v.TargetKey.Equals(configuredTarget, StringComparison.OrdinalIgnoreCase))
                ?? value.Variants.FirstOrDefault();
        else
            SelectedSkillVariant = value.Variants.FirstOrDefault();

        OnPropertyChanged(nameof(SelectedVariantIcon));
        OnPropertyChanged(nameof(HasSkillPreview));
    }

    partial void OnSelectedSkillVariantChanged(SkillVariantItem? value)
    {
        OnPropertyChanged(nameof(SelectedVariantIcon));
        OnPropertyChanged(nameof(HasSkillPreview));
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
        OnPropertyChanged(nameof(SelectedPortalIcon));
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

    private bool CanAddGearSwap()
    {
        if (SelectedSourceBody is null)
            return false;
        var hasTargetBody = SelectedTargetBody is not null
            && !string.Equals(SelectedSourceBody.AoPath, SelectedTargetBody.AoPath, StringComparison.OrdinalIgnoreCase);
        var hasWings = !string.IsNullOrWhiteSpace(SelectedBackAttachment?.AoPath);
        return hasTargetBody || hasWings;
    }

    [RelayCommand(CanExecute = nameof(CanAddGearSwap))]
    private void AddGearSwap()
    {
        if (SelectedSourceBody is null)
            return;
        var targetBody = SelectedTargetBody is not null
            && !string.Equals(SelectedSourceBody.AoPath, SelectedTargetBody.AoPath, StringComparison.OrdinalIgnoreCase)
            ? SelectedTargetBody.AoPath
            : null;
        var wings = string.IsNullOrWhiteSpace(SelectedBackAttachment?.AoPath) ? null : SelectedBackAttachment.AoPath;
        if (targetBody is null && wings is null)
            return;

        Patch.GearSwaps.RemoveAll(g => g.SourceBodyAo.Equals(SelectedSourceBody.AoPath, StringComparison.OrdinalIgnoreCase));
        Patch.GearSwaps.Add(new MtxGearSwap(SelectedSourceBody.AoPath, targetBody, wings));
        RefreshGearSwaps();
        NotifyChanged();
    }

    [RelayCommand]
    private void RemoveGearSwap(GearSwapEntryViewModel entry)
    {
        if (Patch.GearSwaps.Remove(entry.Raw))
        {
            RefreshGearSwaps();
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

    private bool CanRefreshCatalog() => !IsLoadingCatalog && _gamePath() is not null;

    [RelayCommand(CanExecute = nameof(CanRefreshCatalog))]
    private Task RefreshCatalogAsync() => LoadCatalogCoreAsync(forceRescan: true);

    public override void Reload()
    {
        SyncSelectedPortal();
        OnPropertyChanged(nameof(HasSelectedPortal));
        OnPropertyChanged(nameof(SelectedPortalIcon));
        OnPropertyChanged(nameof(SelectedPortalDisplay));
        RefreshSkillSwaps();
        RefreshGearSwaps();
        RefreshCustomSwaps();
    }

    public Task LoadCatalogAsync() => LoadCatalogCoreAsync(forceRescan: false);

    private async Task LoadCatalogCoreAsync(bool forceRescan)
    {
        var path = _gamePath();
        if (path is null)
        {
            CatalogNote = "Select a valid PoE 1 game file above to browse portals, skills and gear MTX.";
            RefreshCatalogCommand.NotifyCanExecuteChanged();
            return;
        }
        if ((!forceRescan && path == _loadedFor) || IsLoadingCatalog)
            return;

        IsLoadingCatalog = true;
        CatalogNote = forceRescan
            ? "Rescanning GGPK for portals, skills, gear and icons…"
            : "Loading MTX catalog…";
        try
        {
            var catalog = await Task.Run(() => MtxCatalog.Load(path, useCache: !forceRescan));
            if (_disposed)
                return;

            _catalog = catalog;
            _loadedFor = path;

            DisposeBitmaps();
            foreach (var (iconPath, dds) in catalog.Icons)
                _bitmaps[iconPath] = DdsBitmapLoader.ToBitmap(dds);

            Bitmap? IconOf(string? iconPath) =>
                iconPath is not null && _bitmaps.TryGetValue(iconPath, out var b) ? b : null;

            _allPortals = catalog.Portals
                .Select(p => new PortalOptionItem(p, IconOf(p.IconPath)))
                .ToList();

            _allSkills = catalog.Skills
                .Select(s => new SkillGroupItem(
                    s,
                    IconOf(s.IconPath),
                    s.Variants.Select(v => new SkillVariantItem(v, IconOf(v.IconPath))).ToList()))
                .ToList();

            _allBodyArmours = catalog.BodyArmours
                .Select(b => new BodyArmourItem(b, IconOf(b.IconPath)))
                .ToList();

            _allBackAttachments =
            [
                NoBackAttachment,
                .. catalog.BackAttachments.Select(c => new BackAttachmentItem(c.Name, c.AoPath, IconOf(c.IconPath))),
            ];

            BaseEffectSuggestions = catalog.BaseEffectPaths;
            MtxPathSuggestions = catalog.MtxPaths;

            RefreshPortalList();
            RefreshSkillList();
            RefreshBodyArmourLists();
            RefreshWingsList();
            Reload();
            CatalogNote = $"{catalog.Portals.Count} portals, {catalog.Skills.Count} skills, {catalog.BackAttachments.Count} wings/cloaks ({_bitmaps.Count} icons).";
        }
        catch (Exception e)
        {
            CatalogNote = "Could not load MTX catalog: " + e.Message;
        }
        finally
        {
            IsLoadingCatalog = false;
            RefreshCatalogCommand.NotifyCanExecuteChanged();
        }
    }

    private void RefreshPortalList()
    {
        _syncingPortal = true;
        try
        {
            var q = PortalSearch.Trim();
            FilteredPortals = q.Length == 0
                ? _allPortals
                : _allPortals.Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            SyncSelectedPortal();
        }
        finally
        {
            _syncingPortal = false;
        }
    }

    private void RefreshSkillList()
    {
        var q = SkillSearch.Trim();
        var filtered = q.Length == 0
            ? _allSkills
            : _allSkills.Where(s =>
                s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.Variants.Any(v => v.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        AvailableSkills = filtered;
        if (SelectedSkillGroup is null || !filtered.Contains(SelectedSkillGroup))
            SelectedSkillGroup = filtered.FirstOrDefault();
    }

    private void RefreshBodyArmourLists()
    {
        RefreshSourceBodyList();
        RefreshTargetBodyList();
    }

    private void RefreshSourceBodyList()
    {
        var cls = SelectedClass?.Code ?? "int";
        var q = SourceBodySearch.Trim();
        var filtered = _allBodyArmours
            .Where(b => b.ClassCode == cls && (q.Length == 0 || b.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        FilteredSourceBodyArmours = filtered;
        if (SelectedSourceBody is null || !filtered.Contains(SelectedSourceBody))
            SelectedSourceBody = filtered.FirstOrDefault();
    }

    private void RefreshTargetBodyList()
    {
        var cls = SelectedClass?.Code ?? "int";
        var q = TargetBodySearch.Trim();
        var filtered = _allBodyArmours
            .Where(b => b.ClassCode == cls && (q.Length == 0 || b.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        FilteredTargetBodyArmours = filtered;
        if (SelectedTargetBody is null || !filtered.Contains(SelectedTargetBody))
            SelectedTargetBody = filtered.FirstOrDefault();
    }

    private void RefreshWingsList()
    {
        var q = WingsSearch.Trim();
        var filtered = q.Length == 0
            ? _allBackAttachments
            : _allBackAttachments.Where(w => w.AoPath is null || w.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        FilteredBackAttachments = filtered;
        if (SelectedBackAttachment is null || !filtered.Contains(SelectedBackAttachment))
            SelectedBackAttachment = filtered.FirstOrDefault();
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
            var group = _allSkills.FirstOrDefault(s => s.SourceKey.Equals(sourceKey, StringComparison.Ordinal));
            var skillName = group?.DisplayName ?? FormatSkillKey(sourceKey);
            var variant = group?.Variants.FirstOrDefault(v => v.TargetKey.Equals(targetKey, StringComparison.OrdinalIgnoreCase));
            var variantName = variant?.Name ?? FormatVariantKey(targetKey);
            var icon = variant?.Icon ?? group?.Icon;
            ActiveSkillSwaps.Add(new SkillSwapEntryViewModel(sourceKey, skillName, variantName, targetKey, icon));
        }
    }

    private void RefreshGearSwaps()
    {
        ActiveGearSwaps.Clear();
        foreach (var gear in Patch.GearSwaps)
        {
            var srcItem = _allBodyArmours.FirstOrDefault(b => b.AoPath.Equals(gear.SourceBodyAo, StringComparison.OrdinalIgnoreCase));
            var dstItem = gear.TargetBodyAo is not null
                ? _allBodyArmours.FirstOrDefault(b => b.AoPath.Equals(gear.TargetBodyAo, StringComparison.OrdinalIgnoreCase))
                : null;
            var wingItem = gear.BackAttachmentAo is not null
                ? _allBackAttachments.FirstOrDefault(w => string.Equals(w.AoPath, gear.BackAttachmentAo, StringComparison.OrdinalIgnoreCase))
                : null;

            var srcName = srcItem is not null
                ? $"{srcItem.Name} ({ClassLabel(srcItem.ClassCode)})"
                : FormatAoFileName(gear.SourceBodyAo);

            var parts = new List<string>(2);
            if (gear.TargetBodyAo is not null)
                parts.Add(dstItem?.Name ?? FormatAoFileName(gear.TargetBodyAo));
            if (gear.BackAttachmentAo is not null)
                parts.Add("+ " + (wingItem?.Name ?? FormatAoFileName(gear.BackAttachmentAo)));

            var icon = dstItem?.Icon ?? wingItem?.Icon ?? srcItem?.Icon;
            ActiveGearSwaps.Add(new GearSwapEntryViewModel(gear, srcName, string.Join(" ", parts), icon));
        }
    }

    private static string ClassLabel(string code) =>
        MtxCatalog.CharacterClasses.FirstOrDefault(c => c.Code == code).DisplayName ?? code;

    private static string FormatAoFileName(string path) =>
        MtxCatalog.FormatName(Path.GetFileNameWithoutExtension(path.TrimEnd('/')));

    private static string FormatSkillKey(string sourceKey)
    {
        if (sourceKey.StartsWith("spell:", StringComparison.Ordinal))
            return MtxCatalog.FormatName(MtxCatalog.StripVersionSuffix(sourceKey["spell:".Length..]));
        if (sourceKey.StartsWith("timeline:", StringComparison.Ordinal))
            return MtxCatalog.FormatName(sourceKey["timeline:".Length..]) + " (Animation)";
        return sourceKey;
    }

    private static string FormatVariantKey(string targetKey)
    {
        var trimmed = targetKey.TrimEnd('/');
        var name = Path.GetFileNameWithoutExtension(trimmed);
        return MtxCatalog.FormatName(string.IsNullOrEmpty(name) ? trimmed : name);
    }

    private void RefreshCustomSwaps()
    {
        ActiveCustomSwaps.Clear();
        foreach (var swap in Patch.CustomSwaps)
            ActiveCustomSwaps.Add(swap);
    }

    private void DisposeBitmaps()
    {
        foreach (var bmp in _bitmaps.Values)
            bmp.Dispose();
        _bitmaps.Clear();
    }

    public override void Dispose()
    {
        _disposed = true;
        DisposeBitmaps();
    }
}
