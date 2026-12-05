using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PoeRedux.Services;

/// <summary>
/// Caches scanned <see cref="MtxCatalog"/> metadata and decoded 2D DDS icons on disk, keyed by game file
/// path, size and last-write timestamp so reopening MTX Swapper takes milliseconds instead of rescanning GGPK.
/// </summary>
public static class MtxCatalogCache
{
    private const int SchemaVersion = 2;

    public static string CacheDirectory { get; set; } = Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
        "PoeRedux", "Cache");

    private sealed class CachedCatalogFile
    {
        public int Schema { get; set; }
        public long FileLength { get; set; }
        public long LastWriteUtcTicks { get; set; }
        public List<PortalMtxOption> Portals { get; set; } = [];
        public List<SkillSwapGroup> Skills { get; set; } = [];
        public List<BodyArmourOption> BodyArmours { get; set; } = [];
        public List<BackAttachmentOption> BackAttachments { get; set; } = [];
        public List<string> BaseEffectPaths { get; set; } = [];
        public List<string> MtxPaths { get; set; } = [];
    }

    public static MtxCatalog? TryLoad(string gamePath)
    {
        try
        {
            var info = new FileInfo(gamePath);
            if (!info.Exists)
                return null;

            var (metaPath, iconsPath) = PathsFor(gamePath);
            if (!File.Exists(metaPath))
                return null;

            var cached = JsonSerializer.Deserialize<CachedCatalogFile>(File.ReadAllText(metaPath));
            if (cached is null
                || cached.Schema != SchemaVersion
                || cached.FileLength != info.Length
                || cached.LastWriteUtcTicks != info.LastWriteTimeUtc.Ticks)
                return null;

            var icons = ReadIcons(iconsPath);
            return new MtxCatalog
            {
                Portals = cached.Portals,
                Skills = cached.Skills,
                BodyArmours = cached.BodyArmours,
                BackAttachments = cached.BackAttachments,
                BaseEffectPaths = cached.BaseEffectPaths,
                MtxPaths = cached.MtxPaths,
                Icons = icons,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    public static void Save(string gamePath, MtxCatalog catalog)
    {
        try
        {
            var info = new FileInfo(gamePath);
            if (!info.Exists)
                return;

            Directory.CreateDirectory(CacheDirectory);
            var (metaPath, iconsPath) = PathsFor(gamePath);

            WriteIcons(iconsPath, catalog.Icons);

            var payload = new CachedCatalogFile
            {
                Schema = SchemaVersion,
                FileLength = info.Length,
                LastWriteUtcTicks = info.LastWriteTimeUtc.Ticks,
                Portals = catalog.Portals.ToList(),
                Skills = catalog.Skills.ToList(),
                BodyArmours = catalog.BodyArmours.ToList(),
                BackAttachments = catalog.BackAttachments.ToList(),
                BaseEffectPaths = catalog.BaseEffectPaths.ToList(),
                MtxPaths = catalog.MtxPaths.ToList(),
            };
            var tmpMeta = metaPath + ".tmp";
            File.WriteAllText(tmpMeta, JsonSerializer.Serialize(payload));
            File.Move(tmpMeta, metaPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Cache is purely a speed optimization; never fail catalog load on disk errors.
        }
    }

    private static (string MetaPath, string IconsPath) PathsFor(string gamePath)
    {
        var normalized = Path.GetFullPath(gamePath).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..12].ToLowerInvariant();
        return (
            Path.Combine(CacheDirectory, $"mtx-{hash}.json"),
            Path.Combine(CacheDirectory, $"mtx-{hash}.icons.gz"));
    }

    private static void WriteIcons(string iconsPath, IReadOnlyDictionary<string, DdsImage> icons)
    {
        var tmp = iconsPath + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
        using (var bw = new BinaryWriter(gz, Encoding.UTF8))
        {
            bw.Write(SchemaVersion);
            bw.Write(icons.Count);
            foreach (var (path, img) in icons)
            {
                bw.Write(path);
                bw.Write(img.Width);
                bw.Write(img.Height);
                bw.Write(img.RgbaPixels.Length);
                bw.Write(img.RgbaPixels);
            }
        }
        File.Move(tmp, iconsPath, overwrite: true);
    }

    private static Dictionary<string, DdsImage> ReadIcons(string iconsPath)
    {
        var result = new Dictionary<string, DdsImage>(StringComparer.Ordinal);
        if (!File.Exists(iconsPath))
            return result;

        using var fs = File.OpenRead(iconsPath);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var br = new BinaryReader(gz, Encoding.UTF8);
        if (br.ReadInt32() != SchemaVersion)
            return result;

        int count = br.ReadInt32();
        if (count < 0 || count > 20_000)
            return result;

        for (int i = 0; i < count; i++)
        {
            var path = br.ReadString();
            int w = br.ReadInt32();
            int h = br.ReadInt32();
            int len = br.ReadInt32();
            if (w <= 0 || h <= 0 || len != w * h * 4)
                break;
            var pixels = br.ReadBytes(len);
            if (pixels.Length != len)
                break;
            result[path] = new DdsImage(w, h, pixels);
        }
        return result;
    }
}
