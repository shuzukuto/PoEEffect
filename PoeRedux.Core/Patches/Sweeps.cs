using LibBundle3.Nodes;
using PoeRedux.Helpers;
using System.Text.Json.Nodes;

namespace PoeRedux.Patches;

public class Particles : FolderSweepPatch
{
    private static readonly FileTransform Blank = _ => Utf16.WithBom("0");

    public override string Id => "particles";
    public override string Name => "Particles";
    public override string Description => "No particle effects";
    public override PatchGroup Group => PatchGroup.VisualNoise;
    public override string Root => "metadata/particles";
    public override IReadOnlyList<string> Extensions { get; } = [".pet", ".trl"];

    // League mechanics and bosses whose particles show what to do or what to avoid.
    public override IReadOnlyList<string> DefaultKept { get; } =
    [
        // Legion
        "metadata/particles/monster_effects/league_legion/rewardsystem",
        "metadata/particles/monster_effects/league_legion/endgame",
        // Delve
        "metadata/particles/monster_effects/league_delve/general",
        // Drox, the Warlord
        "metadata/particles/monster_effects/atlasexiles/adjudicator",
        "metadata/particles/monster_effects/atlasexiles/adjudicatormonsters",
        // Guardian of the Chimera
        "metadata/particles/enviro_effects/act3/blood_temple",
        "metadata/particles/ground_effects_v2/smoke_blind_chimera",
        "metadata/particles/monster_effects/atlasofworldsbosses/chimera",
        // Sirus, Awakener of Worlds
        "metadata/particles/monster_effects/atlasexiles/orion",
    ];

    protected override FileTransform TransformFor(FileNode file) => Blank;
}

public class Effects : FolderSweepPatch
{
    // Client blocks that stay; the rest are removed.
    internal static readonly HashSet<string> KeepBlocks =
    [
        "ClientAnimationController",
        "SoundEvents",
        "BoneGroups",
        "AnimatedRender",
        "SkinMesh",
    ];

    private static readonly FileTransform Strip = Utf16.Edit(text => AoFile.StripClientBlocks(text, KeepBlocks, leaveEmptyBlocks: false));

    public override string Id => "effects";
    public override string Name => "Effects";
    public override string Description => "No skill and spell effects";
    public override PatchGroup Group => PatchGroup.VisualNoise;
    public override string Root => "metadata/effects/spells";
    public override IReadOnlyList<string> Extensions { get; } = [".aoc", ".ao"];

    // League mechanics, bosses and dangerous ground: the effect is the warning.
    public override IReadOnlyList<string> DefaultKept { get; } =
    [
        // Expedition
        "metadata/effects/spells/monsters_effects/league_expedition/dynamic_marker",
        // Atlas bosses, the Maven included
        "metadata/effects/spells/monsters_effects/atlasofworldsbosses",
        // Azmeri
        "metadata/effects/spells/monsters_effects/league_azmeri/guiding_light",
        "metadata/effects/spells/monsters_effects/league_azmeri/monster_fx",
        "metadata/effects/spells/monsters_effects/league_azmeri/resources/affecting_area",
        "metadata/effects/spells/monsters_effects/league_azmeri/resources/feature_room_dust",
        "metadata/effects/spells/monsters_effects/league_azmeri/resources/guiding_light",
        "metadata/effects/spells/monsters_effects/league_azmeri/resources/wisp_doodads",
        // Legion
        "metadata/effects/spells/monsters_effects/league_legion/rewardsystem",
        // Blight
        "metadata/effects/spells/monsters_effects/league_blight/rewardsystem",
        // Archnemesis, Ritual and Ultimatum
        "metadata/effects/spells/monsters_effects/league_archnemesis",
        "metadata/effects/spells/monsters_effects/league_ritual/cold_ritual",
        "metadata/effects/spells/monsters_effects/league_ultimatum/mechanics/fx/arena_limit.pet",
        // Sanctum
        "metadata/effects/spells/monsters_effects/league_sanctum",
        "metadata/effects/spells/monsters_effects/league_hellscape/mechanics",
        // Drox, the Warlord. Its prefix also keeps adjudicatormonsters.
        "metadata/effects/spells/monsters_effects/atlasexiles/adjudicator",
        // Guardian of the Chimera
        "metadata/effects/spells/ground_effects/chimera_smoke",
        "metadata/effects/spells/ground_effects/evil",
        "metadata/effects/spells/ground_effects_v2/smoke_blind_chimera",
        // Sirus, Awakener of Worlds
        "metadata/effects/spells/monsters_effects/atlasexiles/orion",
        // Prophecy
        "metadata/effects/spells/monsters_effects/prophecy_league",
        // Dangerous ground
        "metadata/effects/spells/ground_effects/caustic",
        "metadata/effects/spells/ground_effects_v2/caustic_arrow_ground",
        "metadata/effects/spells/ground_effects_v2/desecrated",
        "metadata/effects/spells/ground_effects_v2/desecrated_maligaro",
        "metadata/effects/spells/ground_effects_v2/desecrated_red",
        "metadata/effects/spells/ground_effects_v3/caustic",
    ];

    protected override FileTransform TransformFor(FileNode file) => Strip;
}

public enum MtxStripMode
{
    Soft,
    Full,
}

public sealed record MtxCategory(string Id, string Name, bool DefaultEnabled, string[] Prefixes);

/// <summary>
/// Removes microtransaction effects by category (Soft: particles/lights/trails, Full: also meshes/models)
/// and optionally silences MTX and pet SoundEvents. Portals, map devices, waypoints and hideout stash stay
/// visible by default.
/// </summary>
public class Mtx : FolderSweepPatch
{
    private static readonly FileTransform Blank = _ => Utf16.WithBom("0");
    private static readonly HashSet<string> SoundOnly = ["SoundEvents"];

    private static readonly HashSet<string> SoftKeep =
    [
        "ClientAnimationController",
        "SoundEvents",
        "BoneGroups",
        "AnimatedRender",
        "SkinMesh",
    ];

    private static readonly HashSet<string> SoftKeepMuted =
    [
        "ClientAnimationController",
        "BoneGroups",
        "AnimatedRender",
        "SkinMesh",
    ];

    private static readonly HashSet<string> FullKeep =
    [
        "ClientAnimationController",
        "SoundEvents",
        "BoneGroups",
    ];

    private static readonly HashSet<string> FullKeepMuted =
    [
        "ClientAnimationController",
        "BoneGroups",
    ];

    private static readonly FileTransform SoftStrip = Utf16.Edit(t => AoFile.StripClientBlocks(t, SoftKeep, leaveEmptyBlocks: false));
    private static readonly FileTransform SoftStripMuted = Utf16.Edit(t => AoFile.StripClientBlocks(t, SoftKeepMuted, leaveEmptyBlocks: false));
    private static readonly FileTransform FullStrip = Utf16.Edit(t => AoFile.StripClientBlocks(t, FullKeep, leaveEmptyBlocks: false));
    private static readonly FileTransform FullStripMuted = Utf16.Edit(t => AoFile.StripClientBlocks(t, FullKeepMuted, leaveEmptyBlocks: false));
    private static readonly FileTransform MuteSoundOnly = Utf16.Edit(t => AoFile.RemoveClientBlocks(t, SoundOnly, leaveEmptyBlocks: false));

    public static IReadOnlyList<MtxCategory> Categories { get; } =
    [
        // Portals must be checked before hideout so hideout/mapdevice matches portals.
        new("portals", "Portals, Map Devices & Waypoints", false,
        [
            "metadata/effects/microtransactions/town_portals/",
            "metadata/effects/microtransactions/hideout/mapdevice/",
            "metadata/effects/microtransactions/misc/mapdevice/",
            "metadata/effects/microtransactions/waypoint/",
        ]),
        new("hideout", "Hideout & Stash MTX", false,
        [
            "metadata/effects/microtransactions/hideout/",
            "metadata/effects/microtransactions/playerstash/",
            "metadata/chests/microtransactions/",
        ]),
        new("pets", "Pets", true,
        [
            "metadata/effects/microtransactions/pets/",
            "metadata/pet/",
        ]),
        new("wings", "Wings & Capes", true,
        [
            "metadata/effects/microtransactions/capes/",
            "metadata/effects/microtransactions/hipattachments/",
        ]),
        new("armour", "Armour & Character FX", true,
        [
            "metadata/effects/microtransactions/bodyarmours/",
            "metadata/effects/microtransactions/head/",
            "metadata/effects/microtransactions/gloves/",
            "metadata/effects/microtransactions/boots/",
            "metadata/effects/microtransactions/characterskin/",
            "metadata/effects/microtransactions/character_fx/",
            "metadata/effects/microtransactions/shapeshiftskin/",
            "metadata/effects/microtransactions/shield/",
            "metadata/items/microtransactioncharactereffects/",
        ]),
        new("auras", "Auras, Charges & Flasks", true,
        [
            "metadata/effects/microtransactions/aura/",
            "metadata/effects/microtransactions/charges/",
            "metadata/effects/microtransactions/flasks/",
            "metadata/effects/microtransactions/rings/",
            "metadata/effects/microtransactions/jewels/",
        ]),
        new("weapons", "Weapon FX & Footprints", true,
        [
            "metadata/effects/microtransactions/weapon_effects/",
            "metadata/effects/microtransactions/weapons/",
            "metadata/effects/microtransactions/foot_prints/",
            "metadata/items/microtransactionitemeffects/",
        ]),
        new("skills", "Skill MTX", true,
        [
            "metadata/effects/microtransactions/spells/",
        ]),
        new("on_kill", "On-Kill, Level-Up & Sprinting", true,
        [
            "metadata/effects/microtransactions/on_kill/",
            "metadata/effects/microtransactions/char_level_up/",
            "metadata/effects/microtransactions/sprinting/",
        ]),
    ];

    public override string Id => "mtx";
    public override string Name => "Microtransactions";
    public override string Description => "Hide or mute shop cosmetic effects";
    public override PatchGroup Group => PatchGroup.VisualNoise;
    public override string Root => "metadata/effects/microtransactions";
    public override IReadOnlyList<string> Extensions { get; } = [".pet", ".trl", ".ao", ".aoc"];

    // Checked in both games on 18 Nov 2026: these folders hold the portal, map device and waypoint effects.
    public override IReadOnlyList<string> DefaultKept { get; } =
    [
        "metadata/effects/microtransactions/town_portals",
        "metadata/effects/microtransactions/hideout/mapdevice",
        "metadata/effects/microtransactions/misc/mapdevice",
        "metadata/effects/microtransactions/waypoint",
    ];

    public MtxStripMode Mode { get; set; } = MtxStripMode.Soft;
    public bool MuteSounds { get; set; }
    public HashSet<string> DisabledCategories { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Temporary MTX prefixes protected during a single Apply pass because <see cref="MtxSwap"/> actively uses them.
    /// </summary>
    internal HashSet<string> TransientProtectedPrefixes { get; } = new(StringComparer.Ordinal);

    public bool IsCategoryEnabled(string categoryId) => !DisabledCategories.Contains(categoryId);

    public void SetCategoryEnabled(string categoryId, bool enabled)
    {
        if (enabled) DisabledCategories.Remove(categoryId);
        else DisabledCategories.Add(categoryId);

        if (categoryId == "portals")
        {
            foreach (var p in DefaultKept)
            {
                if (enabled) Kept.Remove(p);
                else Kept.Add(p);
            }
        }
    }

    public override void Collect(DirectoryNode root, PatchPlan plan)
    {
        var visualTransform = (Mode, MuteSounds) switch
        {
            (MtxStripMode.Soft, false) => SoftStrip,
            (MtxStripMode.Soft, true) => SoftStripMuted,
            (MtxStripMode.Full, false) => FullStrip,
            _ => FullStripMuted,
        };

        var roots = new HashSet<string>(StringComparer.Ordinal) { Root };
        if (IsCategoryEnabled("pets") || MuteSounds)
            roots.Add("metadata/pet");
        if (IsCategoryEnabled("armour"))
            roots.Add("metadata/items/microtransactioncharactereffects");
        if (IsCategoryEnabled("weapons"))
            roots.Add("metadata/items/microtransactionitemeffects");
        if (IsCategoryEnabled("hideout"))
            roots.Add("metadata/chests/microtransactions");

        var exts = Extensions.ToArray();
        foreach (var dirRoot in roots)
        {
            foreach (var file in GameTree.FindFiles(GameTree.FindDirectory(root, dirRoot), exts))
            {
                var path = file.Record.Path;
                if (TransientProtectedPrefixes.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
                    continue;

                if (Kept.Any(k => path.StartsWith(k, StringComparison.Ordinal)))
                {
                    if (MuteSounds && IsAo(file))
                        plan.Add(file, MuteSoundOnly);
                    continue;
                }

                var category = CategoryFor(path);
                if (category is not null && !IsCategoryEnabled(category.Id))
                {
                    if (MuteSounds && category.Id == "pets" && IsAo(file))
                        plan.Add(file, MuteSoundOnly);
                    continue;
                }

                plan.Add(file, IsAo(file) ? visualTransform : Blank);
            }
        }
    }

    private static MtxCategory? CategoryFor(string path)
    {
        foreach (var cat in Categories)
        {
            foreach (var prefix in cat.Prefixes)
            {
                if (path.StartsWith(prefix, StringComparison.Ordinal))
                    return cat;
            }
        }
        return null;
    }

    private static bool IsAo(FileNode file) =>
        file.Name.EndsWith(".ao", StringComparison.OrdinalIgnoreCase)
        || file.Name.EndsWith(".aoc", StringComparison.OrdinalIgnoreCase);

    protected override FileTransform TransformFor(FileNode file) =>
        IsAo(file) ? SoftStrip : Blank;

    public override JsonObject? SaveSettings()
    {
        var settings = base.SaveSettings() ?? new JsonObject();
        if (Mode != MtxStripMode.Soft)
            settings["mode"] = Mode.ToString();
        if (MuteSounds)
            settings["muteSounds"] = true;

        var defaultDisabled = Categories.Where(c => !c.DefaultEnabled).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (!DisabledCategories.SetEquals(defaultDisabled))
            settings["disabledCategories"] = new JsonArray(DisabledCategories.Order(StringComparer.Ordinal).Select(c => (JsonNode?)c).ToArray());

        return settings.Count == 0 ? null : settings;
    }

    public override void LoadSettings(JsonObject settings)
    {
        base.LoadSettings(settings);
        if (settings["mode"] is JsonValue m && m.TryGetValue<string>(out var modeStr) && Enum.TryParse<MtxStripMode>(modeStr, out var parsedMode))
            Mode = parsedMode;
        if (settings["muteSounds"] is JsonValue ms && ms.TryGetValue<bool>(out var mute))
            MuteSounds = mute;
        if (settings["disabledCategories"] is JsonArray arr)
        {
            var valid = Categories.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            DisabledCategories.Clear();
            foreach (var item in arr.OfType<JsonValue>())
            {
                if (item.TryGetValue<string>(out var id) && valid.Contains(id))
                    DisabledCategories.Add(id);
            }
            SetCategoryEnabled("portals", !DisabledCategories.Contains("portals"));
        }
        else if (DefaultKept.All(p => !Kept.Contains(p)))
        {
            DisabledCategories.Remove("portals");
        }
    }

    public override void ResetSettings()
    {
        base.ResetSettings();
        Mode = MtxStripMode.Soft;
        MuteSounds = false;
        DisabledCategories.Clear();
        foreach (var cat in Categories.Where(c => !c.DefaultEnabled))
            DisabledCategories.Add(cat.Id);
    }
}
