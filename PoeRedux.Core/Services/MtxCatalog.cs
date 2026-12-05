using LibBundle3.Records;
using System.Globalization;
using System.Text;

namespace PoeRedux.Services;

public sealed record PortalMtxOption(string Name, string AoPath, string? MapAoPath = null, string? IconPath = null);

public sealed record SkillMtxVariant(string Name, string TargetKey, string? IconPath = null);

public sealed record SkillSwapGroup(string SourceKey, string DisplayName, IReadOnlyList<SkillMtxVariant> Variants, string? IconPath = null);

public sealed record BodyArmourOption(string Name, string ClassCode, string AoPath, string? IconPath = null);

public sealed record BackAttachmentOption(string Name, string AoPath, string? IconPath = null);

public sealed class MtxCatalog
{
    private sealed record IconEntry(string Path, string Key);

    public static readonly IReadOnlyList<(string Code, string DisplayName)> CharacterClasses =
    [
        ("int", "Witch (Int)"),
        ("dex", "Ranger (Dex)"),
        ("str", "Marauder (Str)"),
        ("strdex", "Duelist (Str/Dex)"),
        ("strint", "Templar (Str/Int)"),
        ("dexint", "Shadow (Dex/Int)"),
        ("strdexint", "Scion (Str/Dex/Int)"),
    ];

    // Ordered longest-first so suffix matching picks strdexint before strdex / str / dex / int.
    private static readonly string[] ClassSuffixes =
    [
        "strdexint",
        "strdex",
        "strint",
        "dexint",
        "str",
        "dex",
        "int",
    ];

    private static readonly HashSet<string> GenericSpellFileNames = new(StringComparer.Ordinal)
    {
        "rig.ao",
        "mid.pet",
        "hit.ao",
        "hit.pet",
        "fx.ao",
        "base.ao",
    };

    public IReadOnlyList<PortalMtxOption> Portals { get; init; } = [];
    public IReadOnlyList<SkillSwapGroup> Skills { get; init; } = [];
    public IReadOnlyList<BodyArmourOption> BodyArmours { get; init; } = [];
    public IReadOnlyList<BackAttachmentOption> BackAttachments { get; init; } = [];
    public IReadOnlyList<string> BaseEffectPaths { get; init; } = [];
    public IReadOnlyList<string> MtxPaths { get; init; } = [];
    public IReadOnlyDictionary<string, DdsImage> Icons { get; init; } = new Dictionary<string, DdsImage>(StringComparer.Ordinal);

    private static readonly string[] SwapExtensions = [".ao", ".aoc", ".epk", ".pet", ".trl", ".atl"];

    public static MtxCatalog Load(string gamePath, bool useCache = true)
    {
        if (useCache && MtxCatalogCache.TryLoad(gamePath) is { } cached)
            return cached;

        var loaded = GameIndex.ReadOnly(gamePath, index =>
        {
            var allPaths = index.Files.Values
                .Select(f => f.Path)
                .Where(p => p is not null)
                .Cast<string>()
                .ToList();

            var portalVariationAOs = ReadPortalVariationPaths(index);
            var catalog = BuildFromPaths(allPaths, portalVariationAOs);

            var iconPaths = catalog.Portals.Select(p => p.IconPath)
                .Concat(catalog.Skills.Select(s => s.IconPath))
                .Concat(catalog.Skills.SelectMany(s => s.Variants).Select(v => v.IconPath))
                .Concat(catalog.BodyArmours.Select(b => b.IconPath))
                .Concat(catalog.BackAttachments.Select(c => c.IconPath))
                .Where(p => p is not null)
                .Cast<string>()
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var icons = LoadIcons(index, iconPaths);
            return new MtxCatalog
            {
                Portals = catalog.Portals,
                Skills = catalog.Skills,
                BodyArmours = catalog.BodyArmours,
                BackAttachments = catalog.BackAttachments,
                BaseEffectPaths = catalog.BaseEffectPaths,
                MtxPaths = catalog.MtxPaths,
                Icons = icons,
            };
        });

        if (useCache)
            MtxCatalogCache.Save(gamePath, loaded);

        return loaded;
    }

    internal static MtxCatalog BuildFromPaths(IReadOnlyList<string> allPaths, IReadOnlyList<string>? portalVariationAOs = null)
    {
        var allPathSet = allPaths.ToHashSet(StringComparer.Ordinal);

        var portalIcons = new List<IconEntry>();
        var effectIcons = new List<IconEntry>();
        var skillIcons = new List<IconEntry>();
        var bodyIcons = new List<IconEntry>();
        var capeIcons = new List<IconEntry>();

        foreach (var p in allPaths)
        {
            if (!p.EndsWith(".dds", StringComparison.Ordinal))
                continue;
            var key = NormalizeIconKey(Path.GetFileNameWithoutExtension(p));
            if (key.Length == 0)
                continue;

            if (p.StartsWith("art/2ditems/effects/portals/", StringComparison.Ordinal))
            {
                portalIcons.Add(new IconEntry(p, key));
            }
            else if (p.StartsWith("art/2ditems/armours/bodyarmours/", StringComparison.Ordinal))
            {
                bodyIcons.Add(new IconEntry(p, key));
            }
            else if (p.StartsWith("art/2ditems/effects/", StringComparison.Ordinal))
            {
                var entry = new IconEntry(p, key);
                effectIcons.Add(entry);
                if (key.Contains("portal", StringComparison.Ordinal))
                    portalIcons.Add(entry);
                if (key.Contains("body", StringComparison.Ordinal) || key.Contains("armour", StringComparison.Ordinal))
                    bodyIcons.Add(entry);
                if (key.Contains("wing", StringComparison.Ordinal) || key.Contains("cloak", StringComparison.Ordinal) || key.Contains("cape", StringComparison.Ordinal) || key.Contains("back", StringComparison.Ordinal))
                    capeIcons.Add(entry);
            }
            else if ((p.StartsWith("art/2dart/skillicons/", StringComparison.Ordinal)
                      && !p.Contains("/passives/", StringComparison.Ordinal)
                      && !p.Contains("/4k/", StringComparison.Ordinal))
                     || p.StartsWith("art/2ditems/gems/", StringComparison.Ordinal))
            {
                skillIcons.Add(new IconEntry(p, key));
            }
        }

        var portals = BuildPortals(allPaths, allPathSet, portalVariationAOs, portalIcons);
        var skills = BuildSkillGroups(allPaths, skillIcons, effectIcons);
        var bodyArmours = BuildBodyArmours(allPaths, bodyIcons);
        var backAttachments = BuildBackAttachments(allPaths, capeIcons);

        var baseEffects = allPaths
            .Where(p => (p.StartsWith("metadata/effects/spells/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/miscellaneousobjects/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/items/armours/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/items/weapons/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/characters/", StringComparison.Ordinal))
                     && HasSwapExtension(p))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var mtxFiles = allPaths
            .Where(p => (p.StartsWith("metadata/effects/microtransactions/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/items/armours/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/items/weapons/", StringComparison.Ordinal))
                     && HasSwapExtension(p))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        return new MtxCatalog
        {
            Portals = portals,
            Skills = skills,
            BodyArmours = bodyArmours,
            BackAttachments = backAttachments,
            BaseEffectPaths = baseEffects,
            MtxPaths = mtxFiles,
        };
    }

    private static List<string>? ReadPortalVariationPaths(LibBundle3.Index index)
    {
        if (!index.TryGetFile("data/microtransactionportalvariations.datc64", out var rec))
            return null;
        var bytes = rec.Read();
        if (bytes.Length < 12)
            return null;
        var span = bytes.Span;
        int sep = -1;
        for (int i = 4; i <= span.Length - 8; i++)
        {
            if (span[i] == 0xBB && span[i + 1] == 0xBB && span[i + 2] == 0xBB && span[i + 3] == 0xBB
                && span[i + 4] == 0xBB && span[i + 5] == 0xBB && span[i + 6] == 0xBB && span[i + 7] == 0xBB)
            {
                sep = i;
                break;
            }
        }
        if (sep < 0)
            return null;

        var dataText = Encoding.Unicode.GetString(span[(sep + 8)..]);
        return dataText
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().Replace('\\', '/').ToLowerInvariant())
            .Where(s => s.StartsWith("metadata/effects/microtransactions/town_portals/", StringComparison.Ordinal)
                     && s.EndsWith(".ao", StringComparison.Ordinal))
            .ToList();
    }

    private static Dictionary<string, DdsImage> LoadIcons(LibBundle3.Index index, IReadOnlyList<string> iconPaths)
    {
        var result = new Dictionary<string, DdsImage>(StringComparer.Ordinal);
        if (iconPaths.Count == 0)
            return result;

        var records = new List<FileRecord>(iconPaths.Count);
        foreach (var path in iconPaths)
        {
            if (index.TryGetFile(path, out var rec))
                records.Add(rec);
        }
        if (records.Count == 0)
            return result;

        LibBundle3.Index.Extract(records, (record, content) =>
        {
            if (content is { Length: > 0 } data && record.Path is { } path)
            {
                var decoded = DdsReader.TryDecode(data.Span);
                if (decoded is not null)
                    result[path] = decoded;
            }
            return false;
        });
        return result;
    }

    private static bool HasSwapExtension(string path) =>
        SwapExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static List<PortalMtxOption> BuildPortals(
        IReadOnlyList<string> allPaths,
        HashSet<string> allPathSet,
        IReadOnlyList<string>? portalVariationAOs,
        List<IconEntry> portalIcons)
    {
        const string prefix = "metadata/effects/microtransactions/town_portals/";
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        var byDisplayName = new Dictionary<string, PortalMtxOption>(StringComparer.OrdinalIgnoreCase);

        void TryAddPortal(string aoPath, string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName) || !seenPaths.Add(aoPath))
                return;
            var displayName = FormatName(rawName);
            var mapAo = FindSiblingMapAo(aoPath, allPathSet);
            var icon = FindPortalIcon(displayName, rawName, portalIcons);
            var candidate = new PortalMtxOption(displayName, aoPath, mapAo, icon);

            if (!byDisplayName.TryGetValue(displayName, out var existing)
                || ScorePortalCandidate(candidate) > ScorePortalCandidate(existing))
            {
                byDisplayName[displayName] = candidate;
            }
        }

        if (portalVariationAOs is { Count: > 0 })
        {
            foreach (var p in portalVariationAOs)
            {
                if (!allPathSet.Contains(p) || IsAuxiliaryPortalAo(p))
                    continue;
                var rawName = ExtractPortalRawName(p, prefix);
                TryAddPortal(p, rawName);
            }
        }

        if (byDisplayName.Count == 0)
        {
            var byFolder = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var p in allPaths)
            {
                if (!p.StartsWith(prefix, StringComparison.Ordinal) || !p.EndsWith(".ao", StringComparison.Ordinal))
                    continue;
                if (IsAuxiliaryPortalAo(p))
                    continue;
                var rawName = ExtractPortalRawName(p, prefix);
                if (string.IsNullOrEmpty(rawName))
                    continue;
                if (!byFolder.TryGetValue(rawName, out var list))
                    byFolder[rawName] = list = [];
                list.Add(p);
            }

            foreach (var (rawName, files) in byFolder)
            {
                var main = files
                    .OrderBy(f => f.Contains("fx_", StringComparison.Ordinal) ? 2 : 0)
                    .ThenBy(f => f.Contains("_no_legs", StringComparison.Ordinal) || f.Contains("_legs_only", StringComparison.Ordinal) ? 1 : 0)
                    .ThenBy(f => f.Count(c => c == '/'))
                    .ThenBy(f => f.Length)
                    .First();
                TryAddPortal(main, rawName);
            }
        }

        return byDisplayName.Values
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int ScorePortalCandidate(PortalMtxOption option)
    {
        int score = 0;
        if (option.IconPath is not null) score += 4;
        if (option.MapAoPath is not null) score += 2;
        var file = Path.GetFileNameWithoutExtension(option.AoPath);
        if (!file.Contains("normal", StringComparison.Ordinal) && !file.Contains("alt", StringComparison.Ordinal))
            score += 1;
        return score;
    }

    private static bool IsAuxiliaryPortalAo(string path)
    {
        var file = Path.GetFileNameWithoutExtension(path);
        return path.Contains("/attachments/", StringComparison.Ordinal)
            || path.Contains("/fx/", StringComparison.Ordinal)
            || file.EndsWith("_map", StringComparison.Ordinal)
            || file.Equals("rigmap", StringComparison.Ordinal)
            || file.Contains("_map_", StringComparison.Ordinal)
            || file.EndsWith("_close", StringComparison.Ordinal)
            || file.EndsWith("_open", StringComparison.Ordinal)
            || file.EndsWith("_large", StringComparison.Ordinal)
            || file.EndsWith("_small", StringComparison.Ordinal)
            || file.Contains("smalldevice", StringComparison.Ordinal)
            || file.Contains("_controller", StringComparison.Ordinal)
            || file.Contains("teleport_fx", StringComparison.Ordinal)
            || file.StartsWith("fx_", StringComparison.Ordinal)
            || file.Equals("epkaudio", StringComparison.Ordinal);
    }

    private static string ExtractPortalRawName(string path, string rootPrefix)
    {
        if (!path.StartsWith(rootPrefix, StringComparison.Ordinal))
            return "";
        var rel = path[rootPrefix.Length..];
        var parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return "";

        // Multi-portal shared containers: blendedportal/skeletonportal.ao -> skeletonportal
        if (parts[0].Equals("blendedportal", StringComparison.Ordinal))
            return Path.GetFileNameWithoutExtension(parts[^1]);

        // Walk up from parent directory, skipping generic container names like "ao", "portal", "rig".
        for (int i = parts.Length - 2; i >= 0; i--)
        {
            var seg = parts[i];
            if (seg.Equals("ao", StringComparison.Ordinal)
                || seg.Equals("steam_portals", StringComparison.Ordinal)
                || seg.Equals("ovalportals", StringComparison.Ordinal))
                continue;
            return seg;
        }
        return parts[0];
    }

    internal static string? FindSiblingMapAo(string mainAoPath, IReadOnlySet<string> allPathSet)
    {
        var dir = Path.GetDirectoryName(mainAoPath)?.Replace('\\', '/');
        var file = Path.GetFileNameWithoutExtension(mainAoPath);
        if (string.IsNullOrEmpty(dir))
            return null;

        string[] candidates =
        [
            $"{dir}/{file}_map.ao",
            $"{dir}/rigmap.ao",
            $"{dir}/rig_map.ao",
        ];
        return candidates.FirstOrDefault(allPathSet.Contains);
    }

    private static List<SkillSwapGroup> BuildSkillGroups(
        IReadOnlyList<string> allPaths,
        List<IconEntry> skillIcons,
        List<IconEntry> effectIcons)
    {
        var groups = new List<SkillSwapGroup>();

        const string basePrefix = "metadata/effects/spells/";
        const string mtxPrefix = "metadata/effects/microtransactions/spells/";

        var baseBySkill = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var p in allPaths)
        {
            if (!p.StartsWith(basePrefix, StringComparison.Ordinal) || !HasSwapExtension(p))
                continue;
            var rest = p[basePrefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0)
                continue;
            var skill = rest[..slash];
            if (!baseBySkill.TryGetValue(skill, out var set))
                baseBySkill[skill] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(rest[(slash + 1)..]);
        }

        var mtxByFolder = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var p in allPaths)
        {
            if (!p.StartsWith(mtxPrefix, StringComparison.Ordinal) || !HasSwapExtension(p))
                continue;
            var rest = p[mtxPrefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0)
                continue;
            var folder = rest[..slash];
            if (!mtxByFolder.TryGetValue(folder, out var set))
                mtxByFolder[folder] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(rest[(slash + 1)..]);
        }

        var skillNames = baseBySkill.Keys.ToHashSet(StringComparer.Ordinal);
        var canonicalToBase = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var normToBase = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var s in baseBySkill.Keys)
        {
            var canonical = StripVersionSuffix(s);
            if (!canonicalToBase.TryGetValue(canonical, out var list))
                canonicalToBase[canonical] = list = [];
            list.Add(s);

            var norm = NormalizeRelPath(canonical);
            if (norm.Length >= 5)
            {
                if (!normToBase.TryGetValue(norm, out var nList))
                    normToBase[norm] = nList = [];
                nList.Add(s);
            }
        }

        var variantsBySkill = new Dictionary<string, List<SkillMtxVariant>>(StringComparer.Ordinal);

        foreach (var (mtxFolder, mtxRelFiles) in mtxByFolder)
        {
            bool matchedDirect = false;

            // 1a. Prefix match: e.g. tornado_shot_celestial -> tornado_shot
            var prefixSkill = skillNames
                .Concat(canonicalToBase.Keys)
                .Distinct(StringComparer.Ordinal)
                .Where(s => mtxFolder.StartsWith(s + "_", StringComparison.Ordinal))
                .OrderByDescending(s => s.Length)
                .FirstOrDefault();

            if (prefixSkill is not null)
            {
                var targets = skillNames.Contains(prefixSkill)
                    ? [prefixSkill]
                    : canonicalToBase[prefixSkill];
                foreach (var targetBase in targets)
                {
                    if (FilesOverlap(baseBySkill[targetBase], mtxRelFiles))
                    {
                        var variantRaw = mtxFolder[(prefixSkill.Length + 1)..];
                        var variantName = FormatName(variantRaw);
                        var icon = FindSkillVariantIcon(StripVersionSuffix(targetBase), variantRaw, effectIcons);
                        AddVariant(variantsBySkill, targetBase, new SkillMtxVariant(variantName, mtxPrefix + mtxFolder + "/", icon));
                        matchedDirect = true;
                    }
                }
            }

            // 1b. Nested subfolder match: e.g. metadata/effects/microtransactions/spells/<skill>/<variant>/...
            IEnumerable<string> nestedTargets = skillNames.Contains(mtxFolder)
                ? [mtxFolder]
                : canonicalToBase.TryGetValue(mtxFolder, out var mapped) ? mapped : [];

            foreach (var targetBase in nestedTargets)
            {
                var baseFiles = baseBySkill[targetBase];
                var subFolders = mtxRelFiles
                    .Select(r => r.IndexOf('/') is var s && s > 0 ? r[..s] : null)
                    .Where(s => s is not null)
                    .Cast<string>()
                    .Distinct(StringComparer.Ordinal);

                foreach (var sub in subFolders)
                {
                    var subPrefix = sub + "/";
                    var subRelFiles = mtxRelFiles
                        .Where(r => r.StartsWith(subPrefix, StringComparison.Ordinal))
                        .Select(r => r[subPrefix.Length..])
                        .ToHashSet(StringComparer.Ordinal);
                    if (FilesOverlap(baseFiles, subRelFiles))
                    {
                        var icon = FindSkillVariantIcon(StripVersionSuffix(targetBase), sub, effectIcons);
                        AddVariant(variantsBySkill, targetBase, new SkillMtxVariant(FormatName(sub), mtxPrefix + mtxFolder + "/" + sub + "/", icon));
                        matchedDirect = true;
                    }
                }
            }

            // 1c. Suffix match: e.g. celestial_cyclone -> cyclone, scientistblight -> blight, automaton_icecrash -> ice_crash
            if (!matchedDirect)
            {
                var mtxNorm = NormalizeRelPath(mtxFolder);
                var suffixKey = normToBase.Keys
                    .Where(bn => mtxNorm.Length > bn.Length + 2 && mtxNorm.EndsWith(bn, StringComparison.Ordinal))
                    .OrderByDescending(bn => bn.Length)
                    .FirstOrDefault();

                if (suffixKey is not null)
                {
                    var variantRaw = ExtractSuffixVariantName(mtxFolder, suffixKey);
                    if (variantRaw.Length >= 3)
                    {
                        foreach (var targetBase in normToBase[suffixKey])
                        {
                            if (HasSpecificFileOverlap(baseBySkill[targetBase], mtxRelFiles))
                            {
                                var icon = FindSkillVariantIcon(StripVersionSuffix(targetBase), variantRaw, effectIcons);
                                AddVariant(variantsBySkill, targetBase, new SkillMtxVariant(FormatName(variantRaw), mtxPrefix + mtxFolder + "/", icon));
                            }
                        }
                    }
                }
            }
        }

        foreach (var (skill, variants) in variantsBySkill.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var canonical = StripVersionSuffix(skill);
            groups.Add(new SkillSwapGroup(
                "spell:" + skill,
                FormatName(canonical),
                variants.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                FindBaseSkillIcon(canonical, skillIcons)));
        }

        // 2. Character timeline .atl swaps: metadata/characters/<class>/timelines/<skill>/microtransactions/<variant>.atl
        var timelineVariants = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var baseTimelines = allPaths
            .Where(p => p.StartsWith("metadata/characters/", StringComparison.Ordinal)
                     && p.Contains("/timelines/", StringComparison.Ordinal)
                     && !p.Contains("/microtransactions/", StringComparison.Ordinal)
                     && p.EndsWith(".atl", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var p in allPaths)
        {
            if (!p.StartsWith("metadata/characters/", StringComparison.Ordinal)
                || !p.Contains("/timelines/", StringComparison.Ordinal)
                || !p.Contains("/microtransactions/", StringComparison.Ordinal)
                || !p.EndsWith(".atl", StringComparison.Ordinal))
                continue;

            var parts = p.Split('/');
            if (parts.Length != 7 || parts[3] != "timelines" || parts[5] != "microtransactions")
                continue;

            var charClass = parts[2];
            var skill = parts[4];
            var baseAtl = $"metadata/characters/{charClass}/timelines/{skill}/{skill}.atl";
            if (!baseTimelines.Contains(baseAtl))
                continue;

            var variantFile = parts[6];
            if (!timelineVariants.TryGetValue(skill, out var set))
                timelineVariants[skill] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(variantFile);
        }

        foreach (var (skill, files) in timelineVariants.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var variants = files
                .Select(f =>
                {
                    var namePart = Path.GetFileNameWithoutExtension(f);
                    if (namePart.EndsWith("_" + skill, StringComparison.Ordinal))
                        namePart = namePart[..^(skill.Length + 1)];
                    var icon = FindSkillVariantIcon(skill, namePart, effectIcons);
                    return new SkillMtxVariant(FormatName(namePart), f, icon);
                })
                .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            groups.Add(new SkillSwapGroup(
                "timeline:" + skill,
                FormatName(skill) + " (Animation)",
                variants,
                FindBaseSkillIcon(skill, skillIcons)));
        }

        return groups;
    }

    private static List<BodyArmourOption> BuildBodyArmours(IReadOnlyList<string> allPaths, List<IconEntry> bodyIcons)
    {
        const string prefix = "metadata/items/armours/bodyarmours/";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<BodyArmourOption>();

        foreach (var p in allPaths)
        {
            if (!p.StartsWith(prefix, StringComparison.Ordinal)
                || !p.EndsWith(".ao", StringComparison.Ordinal)
                || p.Contains("/attachments/", StringComparison.Ordinal)
                || p.Contains("/animatedguardian/", StringComparison.Ordinal)
                || p.Contains("/fx/", StringComparison.Ordinal))
                continue;

            var file = Path.GetFileNameWithoutExtension(p);
            string? matchedClass = null;
            string? stem = null;
            foreach (var cls in ClassSuffixes)
            {
                var bodySuffix = "body" + cls;
                if (file.EndsWith(bodySuffix, StringComparison.Ordinal) && file.Length > bodySuffix.Length)
                {
                    matchedClass = cls;
                    stem = file[..^bodySuffix.Length];
                    break;
                }
            }
            if (matchedClass is null || string.IsNullOrEmpty(stem))
                continue;

            var dedupeKey = $"{matchedClass}:{p}";
            if (!seen.Add(dedupeKey))
                continue;

            var displayName = FormatName(stem);
            var icon = FindGearIcon(stem, bodyIcons);
            result.Add(new BodyArmourOption(displayName, matchedClass, p, icon));
        }

        return result
            .OrderBy(b => b.ClassCode, StringComparer.Ordinal)
            .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<BackAttachmentOption> BuildBackAttachments(IReadOnlyList<string> allPaths, List<IconEntry> capeIcons)
    {
        string[] prefixes =
        [
            "metadata/items/armours/capes/",
            "metadata/effects/microtransactions/capes/",
        ];
        var byName = new Dictionary<string, BackAttachmentOption>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in allPaths)
        {
            var matchedPrefix = prefixes.FirstOrDefault(pr => p.StartsWith(pr, StringComparison.Ordinal));
            if (matchedPrefix is null
                || !p.EndsWith("held.ao", StringComparison.Ordinal)
                || p.Contains("/attachments/", StringComparison.Ordinal)
                || p.Contains("/fx/", StringComparison.Ordinal))
                continue;

            var file = Path.GetFileNameWithoutExtension(p);
            var stem = file.EndsWith("held", StringComparison.Ordinal) ? file[..^4] : file;
            if (stem.Length < 3)
                continue;

            var displayName = FormatName(stem);
            var icon = FindGearIcon(stem, capeIcons);
            if (!byName.ContainsKey(displayName) || (byName[displayName].IconPath is null && icon is not null))
                byName[displayName] = new BackAttachmentOption(displayName, p, icon);
        }

        return byName.Values
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ExtractSuffixVariantName(string mtxFolder, string skillNormSuffix)
    {
        var norm = NormalizeRelPath(mtxFolder);
        var variantLen = norm.Length - skillNormSuffix.Length;
        if (variantLen <= 0)
            return "";
        // Prefer substring before the last '_' if mtxFolder uses underscores and the prefix matches length.
        var lastUnderscore = mtxFolder.IndexOf('_');
        if (lastUnderscore > 0 && NormalizeRelPath(mtxFolder[..lastUnderscore]).Length == variantLen)
            return mtxFolder[..lastUnderscore];
        return norm[..variantLen];
    }

    private static string? FindPortalIcon(string displayName, string folderRaw, List<IconEntry> portalIcons)
    {
        if (portalIcons.Count == 0)
            return null;

        var candidates = new[] { NormalizeIconKey(folderRaw), NormalizeIconKey(displayName) }
            .Where(c => c.Length > 0)
            .Distinct()
            .ToList();

        foreach (var c in candidates)
        {
            var bare = c.Replace("portal", "", StringComparison.Ordinal);
            string[] exactKeys = [c, c + "effect", c + "portal", c + "portaleffect", bare + "portal", bare + "portaleffect", bare + "effect"];
            foreach (var key in exactKeys)
            {
                if (portalIcons.FirstOrDefault(d => d.Key == key) is { } exact)
                    return exact.Path;
            }
            if (bare.Length >= 6 && portalIcons.FirstOrDefault(d => d.Key.StartsWith(bare, StringComparison.Ordinal)) is { } prefixMatch)
                return prefixMatch.Path;
        }
        return null;
    }

    private static string? FindBaseSkillIcon(string rawSkill, List<IconEntry> skillIcons)
    {
        if (skillIcons.Count == 0)
            return null;

        var sn = NormalizeIconKey(rawSkill);
        if (sn.Length == 0)
            return null;

        var singular = sn.EndsWith('s') && sn.Length > 4 ? sn[..^1] : sn;
        string[] exactKeys = [sn, sn + "skill", sn + "skillgem", sn + "gem", singular, singular + "skill", singular + "skillgem", singular + "gem"];
        foreach (var key in exactKeys)
        {
            if (skillIcons.FirstOrDefault(d => d.Key == key) is { } exact)
                return exact.Path;
        }
        return null;
    }

    private static string? FindSkillVariantIcon(string rawSkill, string variantRaw, List<IconEntry> effectIcons)
    {
        if (effectIcons.Count == 0)
            return null;

        var sn = NormalizeIconKey(rawSkill);
        var vn = NormalizeIconKey(variantRaw);
        if (sn.Length == 0 || vn.Length == 0)
            return null;

        var exactKeys = new List<string>
        {
            vn + sn,
            vn + sn + "effect",
            vn + sn + "skilleffect",
            sn + vn,
            sn + vn + "effect",
            sn + vn + "skilleffect",
        };
        if (vn.Contains(sn, StringComparison.Ordinal))
        {
            exactKeys.Add(vn);
            exactKeys.Add(vn + "effect");
            exactKeys.Add(vn + "skilleffect");
        }

        foreach (var key in exactKeys)
        {
            if (effectIcons.FirstOrDefault(d => d.Key == key) is { } exact)
                return exact.Path;
        }
        return null;
    }

    private static string? FindGearIcon(string stem, List<IconEntry> gearIcons)
    {
        if (gearIcons.Count == 0)
            return null;

        var key = NormalizeIconKey(stem);
        if (key.Length < 4)
            return null;

        string[] exactKeys = [key, key + "body", key + "bodyarmour", key + "armour", key + "effect", key + "cloak", key + "cape", key + "wings"];
        foreach (var candidate in exactKeys)
        {
            if (gearIcons.FirstOrDefault(d => d.Key == candidate) is { } exact)
                return exact.Path;
        }
        if (key.Length >= 7 && gearIcons.FirstOrDefault(d => d.Key.StartsWith(key, StringComparison.Ordinal)) is { } prefixMatch)
            return prefixMatch.Path;
        return null;
    }

    private static string NormalizeIconKey(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private static bool FilesOverlap(HashSet<string> baseFiles, HashSet<string> mtxFiles)
    {
        if (baseFiles.Overlaps(mtxFiles))
            return true;
        var normBase = baseFiles.Select(NormalizeRelPath).ToHashSet(StringComparer.Ordinal);
        return mtxFiles.Any(m => normBase.Contains(NormalizeRelPath(m)));
    }

    private static bool HasSpecificFileOverlap(HashSet<string> baseFiles, HashSet<string> mtxFiles)
    {
        var normBase = baseFiles
            .Select(f => NormalizeRelPath(Path.GetFileName(f)))
            .Where(f => !GenericSpellFileNames.Contains(f))
            .ToHashSet(StringComparer.Ordinal);
        return mtxFiles.Any(m => normBase.Contains(NormalizeRelPath(Path.GetFileName(m))));
    }

    internal static string NormalizeRelPath(string relPath) => relPath.Replace("_", "", StringComparison.Ordinal);

    public static string StripVersionSuffix(string skillFolder)
    {
        string[] suffixes = ["_new", "_02", "_v2", "_2"];
        foreach (var s in suffixes)
        {
            if (skillFolder.EndsWith(s, StringComparison.Ordinal) && skillFolder.Length > s.Length)
                return skillFolder[..^s.Length];
        }
        return skillFolder;
    }

    private static void AddVariant(Dictionary<string, List<SkillMtxVariant>> map, string key, SkillMtxVariant variant)
    {
        if (!map.TryGetValue(key, out var list))
            map[key] = list = [];
        if (list.All(v => v.TargetKey != variant.TargetKey))
            list.Add(variant);
    }

    public static string FormatName(string raw)
    {
        var spaced = raw.Replace('_', ' ').Replace('-', ' ').Trim();
        if (spaced.EndsWith("portal", StringComparison.OrdinalIgnoreCase) && spaced.Length > 6 && !spaced.EndsWith(" portal", StringComparison.OrdinalIgnoreCase))
            spaced = spaced[..^6] + " Portal";
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced);
    }
}
