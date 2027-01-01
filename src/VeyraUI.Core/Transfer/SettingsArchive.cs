using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using VeyraUI.Core.Folders;
using VeyraUI.Core.Icons;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Model;
using VeyraUI.Core.Recognition;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Transfer;

public sealed record ArchiveFolder(List<string> Path, string? Logo);
public sealed record ArchiveEntity(string Type, string Name, string? Publisher, string? Logo);
public sealed record ArchiveRule(string Name, string Conditions, string? Publisher, string? Platform, string? Category, string? App, List<string>? Folder, string? Kind);
public sealed record ArchiveBinding(string Kind, string Key, List<string> Folder);
public sealed record ArchiveData(string Format, int Version, AppSettings Settings, List<ArchiveFolder> Folders,
    List<ArchiveEntity> Entities, List<ArchiveRule> Rules, List<ArchiveBinding> Bindings);
public sealed record ArchiveContent(ArchiveData Data, IReadOnlyDictionary<string, byte[]> Logos);
public sealed record ArchiveImportResult(int Folders, int Entities, int Rules, int Bindings, int Logos, int Skipped);

/// <summary>
/// The user's own settings as one ZIP: preferences, folder list, own records, taught rules, folder links and logos.
/// No shortcuts and no history. It is a personal backup: rules may contain local paths, so it is not meant for sharing.
/// Import only adds what is missing; nothing on the desktop changes.
/// </summary>
public sealed class SettingsArchive(IStore store, AssetStore assets, Func<DateTimeOffset>? clock = null)
{
    public const string Format = "veyraui-settings", Manifest = "veyraui.json";
    public const int MaxZipBytes = 20_000_000, MaxEntries = 500, MaxLogoBytes = 5_000_000, MaxManifestBytes = 2_000_000;

    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };
    private static readonly HashSet<string> Fields = new() { "fingerprint", "targetPath", "exeName", "url", "workingDir", "iconPath", "installedLocation", "fileName" };
    private static readonly HashSet<string> Ops = new() { "equals", "startsWith", "contains" };

    public byte[] Export()
    {
        var logos = new Dictionary<long, string>();
        var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            string? Logo(long? assetId)
            {
                if (assetId is not { } id || store.Assets.Get(id) is not { } a) return null;
                if (logos.TryGetValue(id, out var name)) return name;
                byte[] bytes;
                try { bytes = assets.Read(a); }
                catch (Exception e) when (e is IOException or InvalidDataException) { return null; }   // a lost logo must not block the backup
                name = "logos/" + Path.GetFileName(a.FileName);
                using (var s = zip.CreateEntry(name).Open()) s.Write(bytes);
                return logos[id] = name;
            }

            var folderService = new FolderService(store);
            List<string> PathOf(long id) => folderService.GetSegments(id).ToList();
            var publishers = store.Publishers.List().ToDictionary(x => x.Id, x => x.Name);
            var platforms = store.Platforms.List().ToDictionary(x => x.Id, x => x.Name);
            var categories = store.Categories.List().ToDictionary(x => x.Id, x => x.Name);
            var apps = store.Apps.List().ToDictionary(x => x.Id, x => x.Name);
            string? Name(Dictionary<long, string> map, long? id) => id is { } i ? map.GetValueOrDefault(i) : null;

            var folders = new List<ArchiveFolder>();
            void Walk(IReadOnlyList<FolderTreeNode> nodes)   // parents first
            {
                foreach (var n in nodes) { folders.Add(new(PathOf(n.Node.Id), Logo(n.Node.IconAssetId))); Walk(n.Children); }
            }
            Walk(folderService.GetTree());

            var entities = store.Publishers.List().Select(x => new ArchiveEntity("publisher", x.Name, null, Logo(x.IconAssetId)))
                .Concat(store.Platforms.List().Select(x => new ArchiveEntity("platform", x.Name, Name(publishers, x.PublisherId), Logo(x.IconAssetId))))
                .Concat(store.Apps.List().Select(x => new ArchiveEntity("app", x.Name, Name(publishers, x.PublisherId), Logo(x.IconAssetId))))
                .ToList();
            var rules = store.UserRules.List().Select(r => new ArchiveRule(r.Name, r.ConditionsJson, Name(publishers, r.PublisherId), Name(platforms, r.PlatformId),
                Name(categories, r.CategoryId), Name(apps, r.AppId), r.FolderId is { } f ? PathOf(f) : null, r.Kind)).ToList();
            var bindings = store.FolderBindings.List().Select(b => new ArchiveBinding(b.EntityKind, b.EntityKey, PathOf(b.FolderId))).ToList();

            var data = new ArchiveData(Format, 1, new SettingsService(store).Load(), folders, entities, rules, bindings);
            using var m = zip.CreateEntry(Manifest).Open();
            m.Write(JsonSerializer.SerializeToUtf8Bytes(data, Json));
        }
        return buffer.ToArray();
    }

    /// <summary>Reads and checks a ZIP in memory. Entry names are never used as file paths.</summary>
    public static ArchiveContent Read(byte[] zipBytes)
    {
        if (zipBytes.Length > MaxZipBytes) throw Bad();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries) throw Bad();
            var manifest = zip.GetEntry(Manifest) ?? zip.GetEntry(LegacyCompatibility.SettingsManifest) ?? throw Bad();
            var data = JsonSerializer.Deserialize<ArchiveData>(ReadBounded(manifest, MaxManifestBytes), Json);
            if (data?.Format == LegacyCompatibility.SettingsFormat) data = data with { Format = Format };
            if (data is not { Format: Format, Version: 1, Settings: not null, Folders: not null, Entities: not null, Rules: not null, Bindings: not null }) throw Bad();
            var logos = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long total = 0;
            foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("logos/", StringComparison.Ordinal)))
            {
                var bytes = ReadBounded(e, MaxLogoBytes);
                if ((total += bytes.Length) > MaxZipBytes * 2L) throw Bad();
                logos[e.FullName] = bytes;
            }
            return new ArchiveContent(data, logos);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException) { throw Bad(); }
    }

    public ArchiveImportResult Import(ArchiveContent content)
    {
        var data = content.Data;
        int folders = 0, entities = 0, rules = 0, bindings = 0, logos = 0, skipped = 0;
        store.InTransaction(() =>
        {
            var folderService = new FolderService(store);

            long? Asset(string? name)
            {
                if (name == null || !content.Logos.TryGetValue(name, out var bytes)) return null;
                try { _ = ImageLoader.Load(bytes); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException) { skipped++; return null; }
                logos++;
                return assets.Add(bytes, "logo", Path.GetFileName(name)).Id;
            }

            long? Folder(List<string>? path)
            {
                if (path == null || path.Count == 0) return null;
                FolderNode? node = null;
                for (var i = 0; i < path.Count; i++)
                {
                    var found = folderService.FindByPath(path.Take(i + 1));
                    if (found == null) { found = folderService.Create(node?.Id, path[i]); folders++; }
                    node = found;
                }
                return node!.Id;
            }

            foreach (var f in data.Folders)
            {
                if (Folder(f.Path) is not { } id) continue;
                if (store.Folders.Get(id)!.IconAssetId == null && Asset(f.Logo) is { } a) folderService.SetIcon(id, a);
            }

            foreach (var e in data.Entities.OrderBy(e => e.Type == "publisher" ? 0 : 1))
            {
                var name = e.Name?.Trim() ?? "";
                if (name.Length is 0 or > 80 || e.Type is not ("publisher" or "platform" or "app")) { skipped++; continue; }
                var pub = e.Publisher == null ? null : store.Publishers.FindByName(e.Publisher)?.Id;
                if (e.Type == "publisher" && store.Publishers.FindByName(name) == null) { store.Publishers.Add(new Publisher(0, name, Sources.User, Asset(e.Logo), _now())); entities++; }
                else if (e.Type == "platform" && store.Platforms.FindByName(name) == null) { store.Platforms.Add(new Platform(0, name, pub, Sources.User, Asset(e.Logo), _now())); entities++; }
                else if (e.Type == "app" && !store.Apps.FindByName(name).Any()) { store.Apps.Add(new AppEntry(0, name, pub, null, null, Sources.User, Asset(e.Logo), _now())); entities++; }
            }

            var mine = Teaching.LoadRules(store);
            var shortcuts = store.Shortcuts.List().Where(s => s.Status == ShortcutStatus.Present)
                .Select(s => new ShortcutFacts(s.FileName, s.Kind, s.Target, s.Arguments, s.WorkingDir, s.IconPath, s.Url, s.Fingerprint, null, null, null)).ToList();
            foreach (var r in data.Rules)
            {
                List<Condition>? conditions;
                try { conditions = JsonSerializer.Deserialize<List<Condition>>(r.Conditions ?? "", Json); }
                catch (JsonException) { conditions = null; }
                if (conditions is not { Count: > 0 and <= 5 } || conditions.Any(c => c == null || !Fields.Contains(c.Field) || !Ops.Contains(c.Op) || string.IsNullOrWhiteSpace(c.Value))
                    || r.Name is not { Length: > 0 and <= 120 }) { skipped++; continue; }
                var json = JsonSerializer.Serialize(conditions.Select(c => new { field = c.Field, op = c.Op, value = c.Value }));
                var already = mine.Any(m => m.Conditions.Count == conditions.Count && conditions.All(c => m.Conditions.Any(x => x.Field == c.Field && x.Op == c.Op && x.Value.Equals(c.Value, StringComparison.OrdinalIgnoreCase))));
                // the rules already on this PC win over imported ones
                var covered = shortcuts.Any(f => conditions.All(c => ConditionMatcher.Matches(c, f)) && mine.Any(m => m.Conditions.All(c => ConditionMatcher.Matches(c, f))));
                if (already || covered) { skipped++; continue; }
                var (pub, plat, cat, app) = Teaching.ResolveEntities(store, r.App, r.Publisher, r.Platform, r.Category, _now());
                var kind = r.Kind != null && Enum.GetNames<EntryKind>().Contains(r.Kind) ? r.Kind : null;
                store.UserRules.Add(new UserRule(0, r.Name, json, pub, plat, cat, app, Folder(r.Folder), kind, _now()));
                rules++;
            }

            foreach (var b in data.Bindings)
            {
                if (string.IsNullOrWhiteSpace(b.Kind) || b.Key is null || b.Key.Length > 120 || b.Folder is not { Count: > 0 }) { skipped++; continue; }
                if (store.FolderBindings.FindByEntity(b.Kind, b.Key) != null) continue;
                store.FolderBindings.Add(new FolderBinding(0, b.Kind, b.Key, Folder(b.Folder)!.Value, _now()));
                bindings++;
            }

            // what touches Windows itself (start-up entry, background watching) stays as it is on this PC
            var settings = new SettingsService(store);
            var current = settings.Load();
            settings.Save(data.Settings with { StartWithWindows = current.StartWithWindows, BackgroundWatch = current.BackgroundWatch, FirstRunCompleted = current.FirstRunCompleted, CheckForUpdates = current.CheckForUpdates });
        });
        return new ArchiveImportResult(folders, entities, rules, bindings, logos, skipped);
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, int max)
    {
        using var s = entry.Open();
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = s.Read(chunk)) > 0)   // the size in the ZIP header is not trusted
        {
            if (buffer.Length + n > max) throw Bad();
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }

    private static VeyraUIException Bad() => new(VeyraUIError.InvalidArchive, "Not a VeyraUI settings file.");
}
