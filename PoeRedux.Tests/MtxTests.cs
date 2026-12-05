using PoeRedux.Helpers;
using PoeRedux.Models;
using PoeRedux.Patches;
using PoeRedux.Services;
using System.Text.Json.Nodes;
using Xunit;

namespace PoeRedux.Tests;

public class MtxTests
{
    private const string SampleAo =
        "version 2\r\n" +
        "client\r\n{\r\n" +
        "\tAnimatedRender\r\n\t{\r\n\t\tmesh = \"art/models/pet.smd\"\r\n\t}\r\n" +
        "\tSkinMesh\r\n\t{\r\n\t\tskin = \"art/models/pet.sm\"\r\n\t}\r\n" +
        "\tSoundEvents\r\n\t{\r\n\t\tevent = \"goblin_song\"\r\n\t}\r\n" +
        "\tParticleEffects\r\n\t{\r\n\t\tparticle = \"art/particles/spark.pet\"\r\n\t}\r\n" +
        "\tClientAnimationController\r\n\t{\r\n\t\tskeleton = \"art/models/pet.ast\"\r\n\t}\r\n" +
        "}\r\n";

    private const string SamplePortalBase =
        "version 2\r\n" +
        "extends \"Metadata/MiscellaneousObjects/Base\"\r\n" +
        "ClientAnimationController { }\r\n" +
        "AnimatedRender\r\n{\r\n\tanimated_object = \"Metadata/Effects/Spells/portal/portal2.ao\"\r\n}\r\n";

    private static PatchResult Apply(SyntheticGame game, params IPatch[] patches) =>
        game.Use(index => PatchRunner.Run(index, patches, PoeGame.PoE1));

    [Fact]
    public void AoFile_RemoveClientBlocks_StripsOnlyNamedBlocks()
    {
        var stripped = AoFile.RemoveClientBlocks(SampleAo, new HashSet<string> { "SoundEvents" }, leaveEmptyBlocks: false)!;
        Assert.DoesNotContain("goblin_song", stripped);
        Assert.Contains("AnimatedRender", stripped);
        Assert.Contains("ParticleEffects", stripped);
        Assert.Contains("ClientAnimationController", stripped);
    }

    [Fact]
    public void Mtx_SoftVsFullMode_RespectsAnimatedRenderAndSkinMesh()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/effects/microtransactions/capes/angel/cape.ao"] = SyntheticGame.Utf16(SampleAo),
            ["metadata/effects/microtransactions/capes/angel/glow.trl"] = SyntheticGame.Utf16("trail_data"),
        };

        using (var softGame = new SyntheticGame(files))
        {
            var mtxSoft = new Mtx { Mode = MtxStripMode.Soft };
            Apply(softGame, mtxSoft);
            var outAo = SyntheticGame.Text(softGame.ReadAll()["metadata/effects/microtransactions/capes/angel/cape.ao"]);
            Assert.Contains("AnimatedRender", outAo);
            Assert.Contains("SkinMesh", outAo);
            Assert.Contains("SoundEvents", outAo);
            Assert.DoesNotContain("ParticleEffects", outAo);
            Assert.Equal("0", SyntheticGame.Text(softGame.ReadAll()["metadata/effects/microtransactions/capes/angel/glow.trl"]));
        }

        using (var fullGame = new SyntheticGame(files))
        {
            var mtxFull = new Mtx { Mode = MtxStripMode.Full };
            Apply(fullGame, mtxFull);
            var outAo = SyntheticGame.Text(fullGame.ReadAll()["metadata/effects/microtransactions/capes/angel/cape.ao"]);
            Assert.DoesNotContain("AnimatedRender", outAo);
            Assert.DoesNotContain("SkinMesh", outAo);
            Assert.DoesNotContain("ParticleEffects", outAo);
            Assert.Contains("ClientAnimationController", outAo);
        }
    }

    [Fact]
    public void Mtx_MuteSounds_SilencesDisabledPetsWithoutHidingVisuals()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/pet/goblin/goblin.ao"] = SyntheticGame.Utf16(SampleAo),
            ["metadata/effects/microtransactions/pets/goblin/sparkles.pet"] = SyntheticGame.Utf16("pet_particles"),
        };

        using var game = new SyntheticGame(files);
        var mtx = new Mtx { Mode = MtxStripMode.Soft, MuteSounds = true };
        mtx.SetCategoryEnabled("pets", false);

        Apply(game, mtx);
        var all = game.ReadAll();
        var goblinAo = SyntheticGame.Text(all["metadata/pet/goblin/goblin.ao"]);
        Assert.DoesNotContain("SoundEvents", goblinAo);
        Assert.DoesNotContain("goblin_song", goblinAo);
        Assert.Contains("AnimatedRender", goblinAo);
        Assert.Contains("ParticleEffects", goblinAo);
        Assert.Equal("pet_particles", SyntheticGame.Text(all["metadata/effects/microtransactions/pets/goblin/sparkles.pet"]));
    }

    [Fact]
    public void Mtx_CategoryToggle_PortalsAndSettingsRoundTrip()
    {
        var mtx = new Mtx { Mode = MtxStripMode.Full, MuteSounds = true };
        Assert.False(mtx.IsCategoryEnabled("portals"));
        Assert.Contains("metadata/effects/microtransactions/town_portals", mtx.Kept);

        mtx.SetCategoryEnabled("portals", true);
        Assert.True(mtx.IsCategoryEnabled("portals"));
        Assert.DoesNotContain("metadata/effects/microtransactions/town_portals", mtx.Kept);

        mtx.SetCategoryEnabled("skills", false);

        var saved = mtx.SaveSettings()!;
        var loaded = new Mtx();
        loaded.LoadSettings(saved);

        Assert.Equal(MtxStripMode.Full, loaded.Mode);
        Assert.True(loaded.MuteSounds);
        Assert.True(loaded.IsCategoryEnabled("portals"));
        Assert.False(loaded.IsCategoryEnabled("skills"));
        Assert.DoesNotContain("metadata/effects/microtransactions/town_portals", loaded.Kept);
    }

    [Fact]
    public void MtxCatalog_BuildFromPaths_DetectsPortalsSpellsAndTimelines()
    {
        string[] paths =
        [
            "metadata/effects/microtransactions/town_portals/celestial/portal.ao",
            "metadata/effects/microtransactions/town_portals/celestial/extra.aoc",
            "metadata/effects/microtransactions/spells/cyclone_auspicious/cyclone.ao",
            "metadata/effects/spells/cyclone/cyclone.ao",
            "metadata/effects/microtransactions/spells/desecrate/stygian/desecrate.epk",
            "metadata/effects/spells/desecrate/desecrate.epk",
            "metadata/characters/marauder/timelines/flameblast/flameblast.atl",
            "metadata/characters/marauder/timelines/flameblast/microtransactions/celestial.atl",
        ];

        var catalog = MtxCatalog.BuildFromPaths(paths);

        var portal = Assert.Single(catalog.Portals);
        Assert.Equal("metadata/effects/microtransactions/town_portals/celestial/portal.ao", portal.AoPath);
        Assert.Contains(catalog.Skills, s => s.SourceKey == "spell:cyclone" && s.Variants.Any(v => v.TargetKey == "metadata/effects/microtransactions/spells/cyclone_auspicious/"));
        Assert.Contains(catalog.Skills, s => s.SourceKey == "spell:desecrate" && s.Variants.Any(v => v.TargetKey == "metadata/effects/microtransactions/spells/desecrate/stygian/"));
        Assert.Contains(catalog.Skills, s => s.SourceKey == "timeline:flameblast" && s.Variants.Any(v => v.TargetKey == "celestial.atl"));
    }

    [Fact]
    public void MtxSwap_PortalsSkillsTimelinesAndCustom_AppliesAndReadsBackupOriginals()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/effects/spells/portal/portal2.ao"] = SyntheticGame.Utf16("base_portal2"),
            ["metadata/effects/spells/portal/town_portal.ao"] = SyntheticGame.Utf16("base_town_portal"),
            ["metadata/effects/spells/portal/portal.ao"] = SyntheticGame.Utf16("base_portal"),
            ["metadata/effects/spells/portal/portal2maproom.ao"] = SyntheticGame.Utf16("base_maproom"),
            ["metadata/effects/microtransactions/town_portals/celestial/portal.ao"] = SyntheticGame.Utf16(SampleAo),
            ["metadata/effects/microtransactions/town_portals/celestial/portal_map.ao"] = SyntheticGame.Utf16("celestial_map_portal"),
            ["metadata/effects/spells/cyclone/cyclone.ao"] = SyntheticGame.Utf16("base_cyclone"),
            ["metadata/effects/microtransactions/spells/cyclone_auspicious/cyclone.ao"] = SyntheticGame.Utf16(SampleAo),
            ["metadata/characters/marauder/timelines/flameblast/flameblast.atl"] = SyntheticGame.Utf16("base_atl"),
            ["metadata/characters/marauder/timelines/flameblast/microtransactions/celestial.atl"] = SyntheticGame.Utf16("celestial_atl"),
            ["metadata/effects/spells/fireball/fireball.epk"] = SyntheticGame.Utf16("base_fireball"),
            ["metadata/effects/microtransactions/spells/fireball_blue/blue.epk"] = SyntheticGame.Utf16("blue_fireball"),
        };

        using var game = new SyntheticGame(files);

        // First apply Mtx cleaner (which strips spells/cyclone_auspicious/cyclone.ao and saves original in BackupStore).
        var cleaner = new Mtx { Mode = MtxStripMode.Full };
        Apply(game, cleaner);
        Assert.DoesNotContain("AnimatedRender", SyntheticGame.Text(game.ReadAll()["metadata/effects/microtransactions/spells/cyclone_auspicious/cyclone.ao"]));

        // Now apply MtxSwap alongside cleaner: skill swap should recover the unstripped original MTX bytes from BackupStore!
        var swap = new MtxSwap
        {
            SelectedPortalAo = "metadata/effects/microtransactions/town_portals/celestial/portal.ao",
        };
        swap.SkillSwaps["spell:cyclone"] = "metadata/effects/microtransactions/spells/cyclone_auspicious/";
        swap.SkillSwaps["timeline:flameblast"] = "celestial.atl";
        swap.CustomSwaps.Add(new MtxFileSwap(
            "metadata/effects/spells/fireball/fireball.epk",
            "metadata/effects/microtransactions/spells/fireball_blue/blue.epk"));

        Apply(game, cleaner, swap);

        var all = game.ReadAll();
        Assert.Contains("ParticleEffects", SyntheticGame.Text(all["metadata/effects/spells/portal/portal2.ao"]));
        Assert.Contains("ParticleEffects", SyntheticGame.Text(all["metadata/effects/spells/portal/town_portal.ao"]));
        Assert.Contains("ParticleEffects", SyntheticGame.Text(all["metadata/effects/spells/portal/portal.ao"]));
        Assert.Equal("celestial_map_portal", SyntheticGame.Text(all["metadata/effects/spells/portal/portal2maproom.ao"]));
        Assert.Contains("ParticleEffects", SyntheticGame.Text(all["metadata/effects/spells/cyclone/cyclone.ao"]));
        Assert.Equal("celestial_atl", SyntheticGame.Text(all["metadata/characters/marauder/timelines/flameblast/flameblast.atl"]));
        Assert.Equal("blue_fireball", SyntheticGame.Text(all["metadata/effects/spells/fireball/fireball.epk"]));
    }

    [Fact]
    public void DdsReader_DecodesDx10RgbaAndBgra32()
    {
        // Minimal 1x1 DX10 DXGI_FORMAT_R8G8B8A8_UNORM (28)
        var dds = new byte[148 + 4];
        dds[0] = (byte)'D'; dds[1] = (byte)'D'; dds[2] = (byte)'S'; dds[3] = (byte)' ';
        BitConverter.TryWriteBytes(dds.AsSpan(12, 4), 1); // height
        BitConverter.TryWriteBytes(dds.AsSpan(16, 4), 1); // width
        BitConverter.TryWriteBytes(dds.AsSpan(80, 4), 0x4u); // DDPF_FOURCC
        dds[84] = (byte)'D'; dds[85] = (byte)'X'; dds[86] = (byte)'1'; dds[87] = (byte)'0';
        BitConverter.TryWriteBytes(dds.AsSpan(128, 4), 28u); // R8G8B8A8_UNORM
        dds[148] = 10; dds[149] = 20; dds[150] = 30; dds[151] = 255;

        var img = DdsReader.TryDecode(dds);
        Assert.NotNull(img);
        Assert.Equal(1, img.Width);
        Assert.Equal(1, img.Height);
        Assert.Equal([10, 20, 30, 255], img.RgbaPixels);
    }

    [Fact]
    public void MtxSwap_SettingsRoundTrip()
    {
        var swap = new MtxSwap
        {
            SelectedPortalAo = "metadata/effects/microtransactions/town_portals/celestial/portal.ao",
        };
        swap.SkillSwaps["spell:cyclone"] = "metadata/effects/microtransactions/spells/cyclone_auspicious/";
        swap.CustomSwaps.Add(new MtxFileSwap("a.ao", "b.ao"));

        var saved = swap.SaveSettings()!;
        var loaded = new MtxSwap();
        loaded.LoadSettings(saved);

        Assert.Equal(swap.SelectedPortalAo, loaded.SelectedPortalAo);
        Assert.Equal(swap.SkillSwaps["spell:cyclone"], loaded.SkillSwaps["spell:cyclone"]);
        Assert.Equal(new MtxFileSwap("a.ao", "b.ao"), Assert.Single(loaded.CustomSwaps));
    }

    [Fact]
    public void MtxCatalog_DetectsReworkedSpellsWithSuffix_LightningTendrilsAndMagmaOrb()
    {
        string[] paths =
        [
            "metadata/effects/spells/lightning_tendrils_new/beam.ao",
            "metadata/effects/spells/lightning_tendrils_new/lightningaoe.ao",
            "metadata/effects/spells/lightning_tendrils_new/orb.ao",
            "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/beam.ao",
            "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/lightning_aoe.ao",
            "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/orb.ao",
            "metadata/effects/spells/magma_orb_02/orb.ao",
            "metadata/effects/microtransactions/spells/magma_orb/celestial/orb.ao",
        ];

        var catalog = MtxCatalog.BuildFromPaths(paths);

        var tendril = Assert.Single(catalog.Skills, s => s.SourceKey == "spell:lightning_tendrils_new");
        Assert.Equal("Lightning Tendrils", tendril.DisplayName);
        Assert.Contains(tendril.Variants, v => v.Name == "Automaton" && v.TargetKey == "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/");

        var magma = Assert.Single(catalog.Skills, s => s.SourceKey == "spell:magma_orb_02");
        Assert.Equal("Magma Orb", magma.DisplayName);
        Assert.Contains(magma.Variants, v => v.Name == "Celestial");
    }

    [Fact]
    public void MtxSwap_LightningTendrilsBuild_SwapsSkillEffectsAndRestoresCleanly()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/effects/spells/lightning_tendrils_new/beam.ao"] = SyntheticGame.Utf16("base_lt_beam"),
            ["metadata/effects/spells/lightning_tendrils_new/orb.ao"] = SyntheticGame.Utf16("base_lt_orb"),
            ["metadata/effects/spells/lightning_tendrils_new/lightningaoe.ao"] = SyntheticGame.Utf16("base_lt_aoe"),
            ["metadata/effects/spells/lightning_tendrils_new/lightningaoe_bigpulse.ao"] = SyntheticGame.Utf16("base_lt_big"),
            ["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/beam.ao"] = SyntheticGame.Utf16("auto_lt_beam"),
            ["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/orb.ao"] = SyntheticGame.Utf16("auto_lt_orb"),
            ["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/lightning_aoe.ao"] = SyntheticGame.Utf16("auto_lt_aoe"),
            ["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/lightning_aoe_big.ao"] = SyntheticGame.Utf16("auto_lt_big"),
        };

        using var game = new SyntheticGame(files);

        var swap = new MtxSwap();
        swap.SkillSwaps["spell:lightning_tendrils_new"] = "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/";
        swap.CustomSwaps.Add(new MtxFileSwap(
            "metadata/effects/spells/lightning_tendrils_new/lightningaoe_bigpulse.ao",
            "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/lightning_aoe_big.ao"));

        Apply(game, swap);
        var patched = game.ReadAll();
        Assert.Equal("auto_lt_beam", SyntheticGame.Text(patched["metadata/effects/spells/lightning_tendrils_new/beam.ao"]));
        Assert.Equal("auto_lt_orb", SyntheticGame.Text(patched["metadata/effects/spells/lightning_tendrils_new/orb.ao"]));
        Assert.Equal("auto_lt_aoe", SyntheticGame.Text(patched["metadata/effects/spells/lightning_tendrils_new/lightningaoe.ao"]));
        Assert.Equal("auto_lt_big", SyntheticGame.Text(patched["metadata/effects/spells/lightning_tendrils_new/lightningaoe_bigpulse.ao"]));

        var restored = game.Use(index => PatchRunner.Restore(index, PoeGame.PoE1), parsePaths: false);
        Assert.Equal(4, restored.FilesRestored);
        var reverted = game.ReadAll();
        Assert.Equal("base_lt_beam", SyntheticGame.Text(reverted["metadata/effects/spells/lightning_tendrils_new/beam.ao"]));
        Assert.Equal("base_lt_aoe", SyntheticGame.Text(reverted["metadata/effects/spells/lightning_tendrils_new/lightningaoe.ao"]));
        Assert.Equal("base_lt_big", SyntheticGame.Text(reverted["metadata/effects/spells/lightning_tendrils_new/lightningaoe_bigpulse.ao"]));
    }

    [Fact]
    public void MtxSwap_WitchChainsOfCommandBuild_SwapsOnlyWitchBodyArmourAndRestores()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao"] = SyntheticGame.Utf16("witch_chains_base"),
            ["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodystr.ao"] = SyntheticGame.Utf16("marauder_chains_base"),
            ["metadata/items/armours/bodyarmours/necrolord/stygian/necrolordstygianbodyint.ao"] = SyntheticGame.Utf16("stygian_necrolord_witch"),
        };

        using var game = new SyntheticGame(files);
        var swap = new MtxSwap();
        swap.CustomSwaps.Add(new MtxFileSwap(
            "metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao",
            "metadata/items/armours/bodyarmours/necrolord/stygian/necrolordstygianbodyint.ao"));

        Apply(game, swap);
        var patched = game.ReadAll();
        Assert.Equal("stygian_necrolord_witch", SyntheticGame.Text(patched["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao"]));
        Assert.Equal("marauder_chains_base", SyntheticGame.Text(patched["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodystr.ao"]));

        var restored = game.Use(index => PatchRunner.Restore(index, PoeGame.PoE1), parsePaths: false);
        Assert.Equal(1, restored.FilesRestored);
        Assert.Equal("witch_chains_base", SyntheticGame.Text(game.ReadAll()["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao"]));
    }

    [Fact]
    public void AoFile_AddAttachedAnimatedObject_InsertsIntoExistingOrNewBlockWithoutDuplicates()
    {
        var withEmptyBlock = "version 3\r\nAttachedAnimatedObject\r\n{\r\n}\r\nclient\r\n{\r\n}\r\n";
        var added = AoFile.AddAttachedAnimatedObject(withEmptyBlock, "wings_attachment", "metadata/items/armours/capes/seraphbattlewingsheld.ao");
        Assert.Contains("attached_object = \"wings_attachment metadata/items/armours/capes/seraphbattlewingsheld.ao\"", added);
        // Adding same target again must be idempotent.
        Assert.Equal(added, AoFile.AddAttachedAnimatedObject(added, "wings_attachment", "metadata/items/armours/capes/seraphbattlewingsheld.ao"));

        var withoutBlock = "version 3\r\nclient\r\n{\r\n\tSkinMesh {}\r\n}\r\n";
        var inserted = AoFile.AddAttachedAnimatedObject(withoutBlock, "wings_attachment", "metadata/items/armours/capes/seraphbattlewingsheld.ao");
        Assert.Contains("AttachedAnimatedObject", inserted);
        Assert.True(inserted.IndexOf("AttachedAnimatedObject", StringComparison.Ordinal) < inserted.IndexOf("client", StringComparison.Ordinal));
    }

    [Fact]
    public void MtxCatalog_DetectsSuffixSkillsBodyArmoursWingsAndCleanPortals()
    {
        string[] paths =
        [
            "metadata/effects/microtransactions/town_portals/chronomancerportal/ao/chronomancerportal.ao",
            "metadata/effects/microtransactions/town_portals/blendedportal/skeletonportal.ao",
            "metadata/effects/microtransactions/town_portals/blendedportal/chromeportal.ao",
            "metadata/effects/spells/cyclone/cyclone.ao",
            "metadata/effects/microtransactions/spells/celestial_cyclone/cyclone.ao",
            "metadata/effects/spells/blight/blightchannelling.ao",
            "metadata/effects/microtransactions/spells/scientistblight/blightchannelling.ao",
            "metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao",
            "metadata/items/armours/bodyarmours/necrolord/stygian/necrolordstygianbodyint.ao",
            "metadata/items/armours/capes/seraphbattlewingsheld.ao",
        ];

        var catalog = MtxCatalog.BuildFromPaths(paths);

        Assert.Contains(catalog.Portals, p => p.Name == "Chronomancer Portal");
        Assert.Contains(catalog.Portals, p => p.Name == "Skeleton Portal");
        Assert.Contains(catalog.Portals, p => p.Name == "Chrome Portal");
        Assert.DoesNotContain(catalog.Portals, p => p.Name == "Ao");

        Assert.Contains(catalog.Skills, s => s.SourceKey == "spell:cyclone" && s.Variants.Any(v => v.Name == "Celestial"));
        Assert.Contains(catalog.Skills, s => s.SourceKey == "spell:blight" && s.Variants.Any(v => v.Name == "Scientist"));
        Assert.Contains(catalog.BodyArmours, b => b.ClassCode == "int" && b.AoPath.EndsWith("chainsofcommandbodyint.ao"));
        Assert.Contains(catalog.BackAttachments, c => c.AoPath.EndsWith("seraphbattlewingsheld.ao"));
    }

    [Fact]
    public void MtxSwap_GearSwapWithWings_SwapsArmourAndInjectsWingsAttachment()
    {
        var baseArmour = "version 3\r\nextends \"Metadata/SkinBodyArmour\"\r\nAttachedAnimatedObject\r\n{\r\n}\r\nclient\r\n{\r\n\tSkinMesh { skin = \"base.sm\" }\r\n}\r\n";
        var mtxArmour = "version 3\r\nextends \"Metadata/SkinBodyArmour\"\r\nAttachedAnimatedObject\r\n{\r\n\tattached_object = \"Spine1 skirt.ao\"\r\n}\r\nclient\r\n{\r\n\tSkinMesh { skin = \"mtx.sm\" }\r\n}\r\n";
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao"] = SyntheticGame.Utf16(baseArmour),
            ["metadata/items/armours/bodyarmours/necrolord/stygian/necrolordstygianbodyint.ao"] = SyntheticGame.Utf16(mtxArmour),
            ["metadata/items/armours/capes/seraphbattlewingsheld.ao"] = SyntheticGame.Utf16("wings_ao"),
        };

        using var game = new SyntheticGame(files);
        var swap = new MtxSwap();
        swap.GearSwaps.Add(new MtxGearSwap(
            "metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao",
            "metadata/items/armours/bodyarmours/necrolord/stygian/necrolordstygianbodyint.ao",
            "metadata/items/armours/capes/seraphbattlewingsheld.ao"));

        Apply(game, swap);
        var outText = SyntheticGame.Text(game.ReadAll()["metadata/items/armours/bodyarmours/chainsofcommand/chainsofcommandbodyint.ao"]);
        Assert.Contains("mtx.sm", outText);
        Assert.Contains("Spine1 skirt.ao", outText);
        Assert.Contains("attached_object = \"wings_attachment metadata/items/armours/capes/seraphbattlewingsheld.ao\"", outText);

        // Settings round-trip for GearSwaps
        var saved = swap.SaveSettings()!;
        var loaded = new MtxSwap();
        loaded.LoadSettings(saved);
        Assert.Single(loaded.GearSwaps);
        Assert.Equal("metadata/items/armours/capes/seraphbattlewingsheld.ao", loaded.GearSwaps[0].BackAttachmentAo);
    }

    [Fact]
    public void MtxSwap_ActiveSwapsProtectedFromMtxCleaner()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/effects/spells/lightning_tendrils_new/beam.ao"] = SyntheticGame.Utf16("base_beam"),
            ["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/beam.ao"] = SyntheticGame.Utf16(SampleAo),
            ["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/fx/beam_start.pet"] = SyntheticGame.Utf16("automaton_pet_data"),
            ["metadata/effects/microtransactions/spells/unrelated_mtx/spark.pet"] = SyntheticGame.Utf16("unrelated_pet_data"),
        };

        using var game = new SyntheticGame(files);
        var cleaner = new Mtx { Mode = MtxStripMode.Full };
        var swap = new MtxSwap();
        swap.SkillSwaps["spell:lightning_tendrils_new"] = "metadata/effects/microtransactions/spells/lightning_tendrils/automaton/";

        Apply(game, cleaner, swap);

        var all = game.ReadAll();
        // Active swapped MTX particles MUST stay intact even with Mtx cleaner enabled!
        Assert.Equal("automaton_pet_data", SyntheticGame.Text(all["metadata/effects/microtransactions/spells/lightning_tendrils/automaton/fx/beam_start.pet"]));
        // Swapped base skill receives unstripped MTX .ao.
        Assert.Contains("ParticleEffects", SyntheticGame.Text(all["metadata/effects/spells/lightning_tendrils_new/beam.ao"]));
        // Unrelated MTX is still stripped by Mtx cleaner.
        Assert.Equal("0", SyntheticGame.Text(all["metadata/effects/microtransactions/spells/unrelated_mtx/spark.pet"]));
    }

    [Fact]
    public void MtxCatalogCache_SaveAndLoad_RoundTripsAndInvalidatesOnFileChange()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "poeredux-cache-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var prevCacheDir = MtxCatalogCache.CacheDirectory;
        try
        {
            MtxCatalogCache.CacheDirectory = Path.Combine(tempRoot, "cache");
            var dummyGame = Path.Combine(tempRoot, "Content.ggpk");
            File.WriteAllText(dummyGame, "v1");

            var original = new MtxCatalog
            {
                Portals = [new PortalMtxOption("Celestial Portal", "a.ao", "a_map.ao", "icon.dds")],
                Skills = [new SkillSwapGroup("spell:cyclone", "Cyclone", [new SkillMtxVariant("Celestial", "mtx/", "cyclone.dds")], "base.dds")],
                BodyArmours = [new BodyArmourOption("Chains Of Command", "int", "chains.ao", "chains.dds")],
                BackAttachments = [new BackAttachmentOption("Seraph Wings", "wings.ao", "wings.dds")],
                BaseEffectPaths = ["base.ao"],
                MtxPaths = ["mtx.ao"],
                Icons = new Dictionary<string, DdsImage>(StringComparer.Ordinal)
                {
                    ["icon.dds"] = new DdsImage(1, 1, [1, 2, 3, 255]),
                },
            };

            MtxCatalogCache.Save(dummyGame, original);
            var hit = MtxCatalogCache.TryLoad(dummyGame);
            Assert.NotNull(hit);
            Assert.Equal("Celestial Portal", Assert.Single(hit.Portals).Name);
            Assert.Equal("Cyclone", Assert.Single(hit.Skills).DisplayName);
            Assert.Single(hit.BodyArmours);
            Assert.Single(hit.BackAttachments);
            Assert.Equal([1, 2, 3, 255], hit.Icons["icon.dds"].RgbaPixels);

            // Modifying the game file invalidates the cache.
            File.WriteAllText(dummyGame, "v2_updated_size");
            Assert.Null(MtxCatalogCache.TryLoad(dummyGame));
        }
        finally
        {
            MtxCatalogCache.CacheDirectory = prevCacheDir;
            try { Directory.Delete(tempRoot, true); } catch (IOException) { }
        }
    }
}
