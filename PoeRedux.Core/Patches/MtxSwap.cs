using LibBundle3.Nodes;
using LibBundle3.Records;
using PoeRedux.Helpers;
using PoeRedux.Models;
using PoeRedux.Services;
using System.Text;
using System.Text.Json.Nodes;

namespace PoeRedux.Patches;

public sealed record MtxFileSwap(string SourcePath, string TargetPath);

public sealed record MtxGearSwap(string SourceBodyAo, string? TargetBodyAo, string? BackAttachmentAo);

/// <summary>
/// Client-side cosmetic swapper for PoE 1:
/// - Default town &amp; map portal replacement (portal2.ao, town_portal.ao, portal.ao, portal2maproom.ao)
/// - Skill effect and character timeline (.atl) MTX swaps
/// - Class-scoped Body Armour skin swap + optional Back Attachment (Wings/Cloak) via AttachedAnimatedObject
/// - Custom file-to-file visual asset swaps
/// </summary>
public class MtxSwap : IPatch, IPatchSettings
{
    private static readonly string[] DefaultTownPortalAos =
    [
        "metadata/effects/spells/portal/portal2.ao",
        "metadata/effects/spells/portal/town_portal.ao",
        "metadata/effects/spells/portal/portal.ao",
    ];

    private const string DefaultMapPortalAo = "metadata/effects/spells/portal/portal2maproom.ao";

    public string Id => "mtx-swap";
    public string Name => "MTX Swapper";
    public string Description => "Swap portal, skills, gear or wings to MTX";
    public PatchGroup Group => PatchGroup.Cosmetics;

    /// <summary>Target portal .ao path (lowercase) replacing the default portal.</summary>
    public string? SelectedPortalAo { get; set; }

    /// <summary>Skill swaps keyed by "spell:&lt;skill&gt;" or "timeline:&lt;skill&gt;" -> MTX target folder or .atl file.</summary>
    public Dictionary<string, string> SkillSwaps { get; } = new(StringComparer.Ordinal);

    /// <summary>Body armour swaps and/or back attachment (wings/cloak) injections.</summary>
    public List<MtxGearSwap> GearSwaps { get; } = [];

    /// <summary>Explicit source-to-target file swaps (lowercase game paths).</summary>
    public List<MtxFileSwap> CustomSwaps { get; } = [];

    public bool HasAnySwap =>
        !string.IsNullOrWhiteSpace(SelectedPortalAo)
        || SkillSwaps.Count > 0
        || GearSwaps.Count > 0
        || CustomSwaps.Count > 0;

    /// <summary>
    /// Returns MTX folder prefixes actively referenced by this swapper so the <see cref="Mtx"/> cleaner
    /// never strips particles/trails needed by your active swaps.
    /// </summary>
    public IReadOnlySet<string> GetProtectedPrefixes()
    {
        var protectedSet = new HashSet<string>(StringComparer.Ordinal);

        static void AddFolder(HashSet<string> set, string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            var norm = path.Trim().Replace('\\', '/').ToLowerInvariant();
            if (norm.EndsWith('/'))
            {
                set.Add(norm);
                return;
            }
            var slash = norm.LastIndexOf('/');
            if (slash > 0)
                set.Add(norm[..(slash + 1)]);
        }

        AddFolder(protectedSet, SelectedPortalAo);

        foreach (var (sourceKey, targetKey) in SkillSwaps)
        {
            if (sourceKey.StartsWith("spell:", StringComparison.Ordinal))
                AddFolder(protectedSet, targetKey);
        }

        foreach (var gear in GearSwaps)
        {
            AddFolder(protectedSet, gear.TargetBodyAo);
            AddFolder(protectedSet, gear.BackAttachmentAo);
        }

        foreach (var custom in CustomSwaps)
            AddFolder(protectedSet, custom.TargetPath);

        return protectedSet;
    }

    public void Collect(DirectoryNode root, PatchPlan plan)
    {
        if (!HasAnySwap)
            return;

        // Open backup read-only if needed so we copy unstripped original MTX bytes even if Mtx cleaner ran before.
        BackupStore? backup = null;
        try
        {
            if (BackupStore.HasBackup(PoeGame.PoE1))
                backup = BackupStore.Open(PoeGame.PoE1);

            // 1. Default portal swap
            if (!string.IsNullOrWhiteSpace(SelectedPortalAo))
                CollectPortalSwap(root, plan, SelectedPortalAo.Trim(), backup);

            // 2. Skill and timeline swaps
            foreach (var (sourceKey, targetKey) in SkillSwaps)
            {
                if (sourceKey.StartsWith("spell:", StringComparison.Ordinal))
                    CollectSpellSwap(root, plan, sourceKey["spell:".Length..], targetKey, backup);
                else if (sourceKey.StartsWith("timeline:", StringComparison.Ordinal))
                    CollectTimelineSwap(root, plan, sourceKey["timeline:".Length..], targetKey, backup);
            }

            // 3. Body armour & Back Attachment (Wings/Cloak) swaps
            foreach (var gear in GearSwaps)
                CollectGearSwap(root, plan, gear, backup);

            // 4. Explicit custom file swaps
            foreach (var swap in CustomSwaps)
            {
                var src = GameTree.FindFile(root, swap.SourcePath);
                var dst = GameTree.FindFile(root, swap.TargetPath);
                if (src is null || dst is null || src.Record == dst.Record)
                    continue;
                var replacement = ReadOriginalOrCurrent(dst.Record, backup);
                plan.Add(src, _ => replacement);
            }
        }
        finally
        {
            backup?.CloseArchives();
        }
    }

    private static void CollectPortalSwap(DirectoryNode root, PatchPlan plan, string selectedPortalAo, BackupStore? backup)
    {
        var normalized = selectedPortalAo.Replace('\\', '/').ToLowerInvariant();
        var portalTarget = GameTree.FindFile(root, normalized);
        if (portalTarget is null)
            return;

        var portalBytes = ReadOriginalOrCurrent(portalTarget.Record, backup);
        foreach (var basePath in DefaultTownPortalAos)
        {
            var basePortal = GameTree.FindFile(root, basePath);
            if (basePortal is not null && basePortal.Record != portalTarget.Record)
                plan.Add(basePortal, _ => portalBytes);
        }

        var mapBase = GameTree.FindFile(root, DefaultMapPortalAo);
        if (mapBase is not null)
        {
            var mapTarget = FindMapPortalTarget(root, normalized) ?? portalTarget;
            if (mapBase.Record != mapTarget.Record)
            {
                var mapBytes = mapTarget == portalTarget ? portalBytes : ReadOriginalOrCurrent(mapTarget.Record, backup);
                plan.Add(mapBase, _ => mapBytes);
            }
        }
    }

    private static FileNode? FindMapPortalTarget(DirectoryNode root, string portalAoPath)
    {
        var dir = Path.GetDirectoryName(portalAoPath)?.Replace('\\', '/');
        var file = Path.GetFileNameWithoutExtension(portalAoPath);
        if (string.IsNullOrEmpty(dir))
            return null;

        string[] candidates =
        [
            $"{dir}/{file}_map.ao",
            $"{dir}/rigmap.ao",
            $"{dir}/rig_map.ao",
        ];
        foreach (var c in candidates)
        {
            if (GameTree.FindFile(root, c) is { } hit)
                return hit;
        }
        return null;
    }

    private static void CollectSpellSwap(DirectoryNode root, PatchPlan plan, string skill, string mtxPrefix, BackupStore? backup)
    {
        var basePrefix = $"metadata/effects/spells/{skill}/";
        var baseDir = GameTree.FindDirectory(root, basePrefix.TrimEnd('/'));
        var mtxDir = GameTree.FindDirectory(root, mtxPrefix.TrimEnd('/'));
        if (baseDir is null || mtxDir is null)
            return;

        string[] exts = [".ao", ".aoc", ".epk", ".pet", ".trl"];
        var mtxByRelative = new Dictionary<string, FileNode>(StringComparer.Ordinal);
        var mtxByNormalizedRel = new Dictionary<string, FileNode>(StringComparer.Ordinal);
        var mtxByNormalizedName = new Dictionary<string, FileNode?>(StringComparer.Ordinal);

        foreach (var f in GameTree.FindFiles(mtxDir, exts))
        {
            if (!f.Record.Path.StartsWith(mtxPrefix, StringComparison.Ordinal))
                continue;
            var rel = f.Record.Path[mtxPrefix.Length..];
            mtxByRelative[rel] = f;
            mtxByNormalizedRel.TryAdd(MtxCatalog.NormalizeRelPath(rel), f);

            var normName = MtxCatalog.NormalizeRelPath(Path.GetFileName(rel));
            // Only allow basename fallback when unique inside the MTX folder (null marks ambiguous).
            if (mtxByNormalizedName.ContainsKey(normName))
                mtxByNormalizedName[normName] = null;
            else
                mtxByNormalizedName[normName] = f;
        }

        foreach (var baseFile in GameTree.FindFiles(baseDir, exts))
        {
            if (!baseFile.Record.Path.StartsWith(basePrefix, StringComparison.Ordinal))
                continue;
            var rel = baseFile.Record.Path[basePrefix.Length..];
            if (!mtxByRelative.TryGetValue(rel, out var mtxFile)
                && !mtxByNormalizedRel.TryGetValue(MtxCatalog.NormalizeRelPath(rel), out mtxFile))
            {
                var normName = MtxCatalog.NormalizeRelPath(Path.GetFileName(rel));
                if (!mtxByNormalizedName.TryGetValue(normName, out mtxFile) || mtxFile is null)
                    continue;
            }

            var replacement = ReadOriginalOrCurrent(mtxFile.Record, backup);
            plan.Add(baseFile, _ => replacement);
        }
    }

    private static void CollectTimelineSwap(DirectoryNode root, PatchPlan plan, string skill, string mtxFileName, BackupStore? backup)
    {
        var characters = GameTree.FindDirectory(root, "metadata/characters");
        if (characters is null)
            return;

        foreach (var classDir in characters.Children.OfType<DirectoryNode>())
        {
            var baseAtl = GameTree.FindFile(classDir, $"timelines/{skill}/{skill}.atl");
            var mtxAtl = GameTree.FindFile(classDir, $"timelines/{skill}/microtransactions/{mtxFileName}");
            if (baseAtl is null || mtxAtl is null)
                continue;

            var replacement = ReadOriginalOrCurrent(mtxAtl.Record, backup);
            plan.Add(baseAtl, _ => replacement);
        }
    }

    private static void CollectGearSwap(DirectoryNode root, PatchPlan plan, MtxGearSwap gear, BackupStore? backup)
    {
        var src = GameTree.FindFile(root, gear.SourceBodyAo);
        if (src is null)
            return;

        byte[]? targetBytes = null;
        if (!string.IsNullOrWhiteSpace(gear.TargetBodyAo))
        {
            var dst = GameTree.FindFile(root, gear.TargetBodyAo);
            if (dst is not null && dst.Record != src.Record)
                targetBytes = ReadOriginalOrCurrent(dst.Record, backup);
        }

        string? wingPath = null;
        if (!string.IsNullOrWhiteSpace(gear.BackAttachmentAo))
        {
            var wingNode = GameTree.FindFile(root, gear.BackAttachmentAo);
            if (wingNode is not null)
                wingPath = wingNode.Record.Path;
        }

        if (targetBytes is null && wingPath is null)
            return;

        plan.Add(src, current =>
        {
            var startingBytes = targetBytes ?? current;
            if (wingPath is null)
                return startingBytes;

            var text = Encoding.Unicode.GetString(startingBytes);
            var updated = AoFile.AddAttachedAnimatedObject(text, "wings_attachment", wingPath);
            return Utf16.WithBom(updated);
        });
    }

    private static byte[] ReadOriginalOrCurrent(FileRecord record, BackupStore? backup)
    {
        if (backup is not null && backup.Entries.TryGetValue(record.Path, out var entry) && entry.IsPatched)
        {
            try
            {
                return backup.ReadOriginal(record.Path);
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                // Fall back to current bytes if the backup entry cannot be read.
            }
        }
        return record.Read().ToArray();
    }

    public JsonObject? SaveSettings()
    {
        if (!HasAnySwap)
            return null;

        var settings = new JsonObject();
        if (!string.IsNullOrWhiteSpace(SelectedPortalAo))
            settings["portal"] = SelectedPortalAo;

        if (SkillSwaps.Count > 0)
        {
            var skills = new JsonObject();
            foreach (var (k, v) in SkillSwaps.OrderBy(p => p.Key, StringComparer.Ordinal))
                skills[k] = v;
            settings["skills"] = skills;
        }

        if (GearSwaps.Count > 0)
        {
            var gear = new JsonArray();
            foreach (var g in GearSwaps)
            {
                var obj = new JsonObject { ["source"] = g.SourceBodyAo };
                if (!string.IsNullOrWhiteSpace(g.TargetBodyAo))
                    obj["target"] = g.TargetBodyAo;
                if (!string.IsNullOrWhiteSpace(g.BackAttachmentAo))
                    obj["wings"] = g.BackAttachmentAo;
                gear.Add(obj);
            }
            settings["gear"] = gear;
        }

        if (CustomSwaps.Count > 0)
        {
            var custom = new JsonArray();
            foreach (var swap in CustomSwaps)
                custom.Add(new JsonObject { ["source"] = swap.SourcePath, ["target"] = swap.TargetPath });
            settings["custom"] = custom;
        }

        return settings;
    }

    public void LoadSettings(JsonObject settings)
    {
        ResetSettings();
        if (settings["portal"] is JsonValue p && p.TryGetValue<string>(out var portal) && !string.IsNullOrWhiteSpace(portal))
            SelectedPortalAo = portal.Trim().Replace('\\', '/').ToLowerInvariant();

        if (settings["skills"] is JsonObject skills)
        {
            foreach (var (k, v) in skills)
            {
                if (v is JsonValue sv && sv.TryGetValue<string>(out var target) && !string.IsNullOrWhiteSpace(target))
                    SkillSwaps[k] = target.Trim().Replace('\\', '/');
            }
        }

        if (settings["gear"] is JsonArray gear)
        {
            foreach (var item in gear.OfType<JsonObject>())
            {
                if (item["source"] is not JsonValue s || !s.TryGetValue<string>(out var src) || string.IsNullOrWhiteSpace(src))
                    continue;
                string? target = item["target"] is JsonValue t && t.TryGetValue<string>(out var tv) && !string.IsNullOrWhiteSpace(tv)
                    ? tv.Trim().Replace('\\', '/').ToLowerInvariant()
                    : null;
                string? wings = item["wings"] is JsonValue w && w.TryGetValue<string>(out var wv) && !string.IsNullOrWhiteSpace(wv)
                    ? wv.Trim().Replace('\\', '/').ToLowerInvariant()
                    : null;
                if (target is not null || wings is not null)
                    GearSwaps.Add(new MtxGearSwap(src.Trim().Replace('\\', '/').ToLowerInvariant(), target, wings));
            }
        }

        if (settings["custom"] is JsonArray custom)
        {
            foreach (var item in custom.OfType<JsonObject>())
            {
                if (item["source"] is JsonValue s && s.TryGetValue<string>(out var src)
                    && item["target"] is JsonValue t && t.TryGetValue<string>(out var dst)
                    && !string.IsNullOrWhiteSpace(src) && !string.IsNullOrWhiteSpace(dst))
                {
                    CustomSwaps.Add(new MtxFileSwap(
                        src.Trim().Replace('\\', '/').ToLowerInvariant(),
                        dst.Trim().Replace('\\', '/').ToLowerInvariant()));
                }
            }
        }
    }

    public void ResetSettings()
    {
        SelectedPortalAo = null;
        SkillSwaps.Clear();
        GearSwaps.Clear();
        CustomSwaps.Clear();
    }
}
