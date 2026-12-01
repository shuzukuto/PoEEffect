using System.Globalization;

namespace PoeRedux.Services;

public sealed record PortalMtxOption(string Name, string AoPath);

public sealed record SkillMtxVariant(string Name, string TargetKey);

public sealed record SkillSwapGroup(string SourceKey, string DisplayName, IReadOnlyList<SkillMtxVariant> Variants);

public sealed class MtxCatalog
{
    public IReadOnlyList<PortalMtxOption> Portals { get; init; } = [];
    public IReadOnlyList<SkillSwapGroup> Skills { get; init; } = [];
    public IReadOnlyList<string> BaseEffectPaths { get; init; } = [];
    public IReadOnlyList<string> MtxPaths { get; init; } = [];

    private static readonly string[] SwapExtensions = [".ao", ".aoc", ".epk", ".pet", ".trl", ".atl"];

    public static MtxCatalog Load(string gamePath) => GameIndex.ReadOnly(gamePath, index =>
    {
        var allPaths = index.Files.Values
            .Select(f => f.Path)
            .Where(p => p is not null)
            .Cast<string>()
            .ToList();
        return BuildFromPaths(allPaths);
    });

    internal static MtxCatalog BuildFromPaths(IReadOnlyList<string> allPaths)
    {
        var portals = BuildPortals(allPaths);
        var skills = BuildSkillGroups(allPaths);

        var baseEffects = allPaths
            .Where(p => (p.StartsWith("metadata/effects/spells/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/miscellaneousobjects/", StringComparison.Ordinal)
                      || p.StartsWith("metadata/characters/", StringComparison.Ordinal))
                     && HasSwapExtension(p))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        var mtxFiles = allPaths
            .Where(p => p.StartsWith("metadata/effects/microtransactions/", StringComparison.Ordinal) && HasSwapExtension(p))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

        return new MtxCatalog
        {
            Portals = portals,
            Skills = skills,
            BaseEffectPaths = baseEffects,
            MtxPaths = mtxFiles,
        };
    }

    private static bool HasSwapExtension(string path) =>
        SwapExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static List<PortalMtxOption> BuildPortals(IReadOnlyList<string> allPaths)
    {
        const string prefix = "metadata/effects/microtransactions/town_portals/";
        var byFolder = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var p in allPaths)
        {
            if (!p.StartsWith(prefix, StringComparison.Ordinal) || !p.EndsWith(".ao", StringComparison.Ordinal))
                continue;
            var rest = p[prefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0)
                continue;
            var folder = rest[..slash];
            if (!byFolder.TryGetValue(folder, out var list))
                byFolder[folder] = list = [];
            list.Add(p);
        }

        var result = new List<PortalMtxOption>(byFolder.Count);
        foreach (var (folder, files) in byFolder)
        {
            var main = files
                .OrderBy(f => f.Contains("/attachments/", StringComparison.Ordinal) ? 2 : 0)
                .ThenBy(f => f.Contains("_map", StringComparison.Ordinal) ? 1 : 0)
                .ThenBy(f => f.Contains("_large", StringComparison.Ordinal) || f.Contains("_small", StringComparison.Ordinal) ? 1 : 0)
                .ThenBy(f => f.Contains("_no_legs", StringComparison.Ordinal) || f.Contains("_legs_only", StringComparison.Ordinal) ? 1 : 0)
                .ThenBy(f => f.Count(c => c == '/'))
                .ThenBy(f => f.Length)
                .First();
            result.Add(new PortalMtxOption(FormatName(folder), main));
        }
        return result.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<SkillSwapGroup> BuildSkillGroups(IReadOnlyList<string> allPaths)
    {
        var groups = new List<SkillSwapGroup>();

        // 1. Spell folder swaps (metadata/effects/spells/<skill>/... -> metadata/effects/microtransactions/spells/<variant>/...)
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
        foreach (var s in baseBySkill.Keys)
        {
            var canonical = StripVersionSuffix(s);
            if (!canonicalToBase.TryGetValue(canonical, out var list))
                canonicalToBase[canonical] = list = [];
            list.Add(s);
        }

        var variantsBySkill = new Dictionary<string, List<SkillMtxVariant>>(StringComparer.Ordinal);

        foreach (var (mtxFolder, mtxRelFiles) in mtxByFolder)
        {
            // Sibling match: e.g. tornado_shot_celestial -> tornado_shot (or tornado_shot_new)
            var baseSkill = skillNames
                .Concat(canonicalToBase.Keys)
                .Distinct(StringComparer.Ordinal)
                .Where(s => mtxFolder.StartsWith(s + "_", StringComparison.Ordinal))
                .OrderByDescending(s => s.Length)
                .FirstOrDefault();

            if (baseSkill is not null)
            {
                var targets = skillNames.Contains(baseSkill)
                    ? [baseSkill]
                    : canonicalToBase[baseSkill];
                foreach (var targetBase in targets)
                {
                    if (FilesOverlap(baseBySkill[targetBase], mtxRelFiles))
                    {
                        var variantName = FormatName(mtxFolder[(baseSkill.Length + 1)..]);
                        AddVariant(variantsBySkill, targetBase, new SkillMtxVariant(variantName, mtxPrefix + mtxFolder + "/"));
                    }
                }
            }

            // Nested subfolder match: e.g. metadata/effects/microtransactions/spells/<skill>/<variant>/...
            // Also handles reworked base folders such as lightning_tendrils_new <-> lightning_tendrils.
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
                        AddVariant(variantsBySkill, targetBase, new SkillMtxVariant(FormatName(sub), mtxPrefix + mtxFolder + "/" + sub + "/"));
                }
            }
        }

        foreach (var (skill, variants) in variantsBySkill.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            groups.Add(new SkillSwapGroup(
                "spell:" + skill,
                FormatName(StripVersionSuffix(skill)),
                variants.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList()));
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
            // metadata / characters / <class> / timelines / <skill> / microtransactions / <variant>.atl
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
                    return new SkillMtxVariant(FormatName(namePart), f);
                })
                .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            groups.Add(new SkillSwapGroup(
                "timeline:" + skill,
                FormatName(skill) + " (Animation)",
                variants));
        }

        return groups;
    }

    private static bool FilesOverlap(HashSet<string> baseFiles, HashSet<string> mtxFiles)
    {
        if (baseFiles.Overlaps(mtxFiles))
            return true;
        var normBase = baseFiles.Select(NormalizeRelPath).ToHashSet(StringComparer.Ordinal);
        return mtxFiles.Any(m => normBase.Contains(NormalizeRelPath(m)));
    }

    internal static string NormalizeRelPath(string relPath) => relPath.Replace("_", "", StringComparison.Ordinal);

    internal static string StripVersionSuffix(string skillFolder)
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

    internal static string FormatName(string raw)
    {
        var spaced = raw.Replace('_', ' ').Replace('-', ' ').Trim();
        if (spaced.EndsWith("portal", StringComparison.OrdinalIgnoreCase) && spaced.Length > 6 && !spaced.EndsWith(" portal", StringComparison.OrdinalIgnoreCase))
            spaced = spaced[..^6] + " Portal";
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced);
    }
}
