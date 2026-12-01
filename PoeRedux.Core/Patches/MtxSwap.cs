using LibBundle3.Nodes;
using LibBundle3.Records;
using PoeRedux.Helpers;
using PoeRedux.Models;
using PoeRedux.Services;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PoeRedux.Patches;

public sealed record MtxFileSwap(string SourcePath, string TargetPath);

/// <summary>
/// Client-side cosmetic swapper for PoE 1:
/// - Default town & map portal replacement via metadata/miscellaneousobjects/portalbase.ot
/// - Skill effect and character timeline (.atl) MTX swaps
/// - Custom file-to-file visual asset swaps
/// </summary>
public class MtxSwap : IPatch, IPatchSettings
{
    private const string DefaultPortalAo = "Metadata/Effects/Spells/portal/portal2.ao";
    private static readonly Regex PortalAnimatedObject = new(
        @"animated_object\s*=\s*""[^""]*""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public string Id => "mtx-swap";
    public string Name => "MTX Swapper";
    public string Description => "Swap portal, skills or files to MTX";
    public PatchGroup Group => PatchGroup.Cosmetics;

    /// <summary>Target portal .ao path (lowercase or mixed case) replacing the default portal.</summary>
    public string? SelectedPortalAo { get; set; }

    /// <summary>Skill swaps keyed by "spell:&lt;skill&gt;" or "timeline:&lt;skill&gt;" -> MTX target folder or .atl file.</summary>
    public Dictionary<string, string> SkillSwaps { get; } = new(StringComparer.Ordinal);

    /// <summary>Explicit source-to-target file swaps (lowercase game paths).</summary>
    public List<MtxFileSwap> CustomSwaps { get; } = [];

    public bool HasAnySwap =>
        !string.IsNullOrWhiteSpace(SelectedPortalAo)
        || SkillSwaps.Count > 0
        || CustomSwaps.Count > 0;

    public void Collect(DirectoryNode root, PatchPlan plan)
    {
        if (!HasAnySwap)
            return;

        // 1. Default portal swap in portalbase.ot
        if (!string.IsNullOrWhiteSpace(SelectedPortalAo))
        {
            var portalTarget = GameTree.FindFile(root, SelectedPortalAo.Trim());
            var portalBase = GameTree.FindFile(root, "metadata/miscellaneousobjects/portalbase.ot");
            if (portalTarget is not null && portalBase is not null)
            {
                var replacementPath = portalTarget.Record.Path;
                plan.Add(portalBase, Utf16.Edit(text => ReplacePortalAo(text, replacementPath)));
            }
        }

        // Open backup read-only if needed so we copy unstripped original MTX bytes even if Mtx cleaner ran before.
        BackupStore? backup = null;
        try
        {
            if ((SkillSwaps.Count > 0 || CustomSwaps.Count > 0) && BackupStore.HasBackup(PoeGame.PoE1))
                backup = BackupStore.Open(PoeGame.PoE1);

            // 2. Skill and timeline swaps
            foreach (var (sourceKey, targetKey) in SkillSwaps)
            {
                if (sourceKey.StartsWith("spell:", StringComparison.Ordinal))
                    CollectSpellSwap(root, plan, sourceKey["spell:".Length..], targetKey, backup);
                else if (sourceKey.StartsWith("timeline:", StringComparison.Ordinal))
                    CollectTimelineSwap(root, plan, sourceKey["timeline:".Length..], targetKey, backup);
            }

            // 3. Explicit custom file swaps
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

    internal static string? ReplacePortalAo(string text, string targetPortalAo)
    {
        if (!PortalAnimatedObject.IsMatch(text))
            return null;
        var updated = PortalAnimatedObject.Replace(text, $"animated_object = \"{targetPortalAo}\"", 1);
        return string.Equals(updated, text, StringComparison.Ordinal) ? null : updated;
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
        var mtxByNormalized = new Dictionary<string, FileNode>(StringComparer.Ordinal);
        foreach (var f in GameTree.FindFiles(mtxDir, exts))
        {
            if (!f.Record.Path.StartsWith(mtxPrefix, StringComparison.Ordinal))
                continue;
            var rel = f.Record.Path[mtxPrefix.Length..];
            mtxByRelative[rel] = f;
            mtxByNormalized.TryAdd(MtxCatalog.NormalizeRelPath(rel), f);
        }

        foreach (var baseFile in GameTree.FindFiles(baseDir, exts))
        {
            if (!baseFile.Record.Path.StartsWith(basePrefix, StringComparison.Ordinal))
                continue;
            var rel = baseFile.Record.Path[basePrefix.Length..];
            if (!mtxByRelative.TryGetValue(rel, out var mtxFile)
                && !mtxByNormalized.TryGetValue(MtxCatalog.NormalizeRelPath(rel), out mtxFile))
                continue;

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
        CustomSwaps.Clear();
    }
}
