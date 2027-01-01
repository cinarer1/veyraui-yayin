using System.Text.Json;
using VeyraUI.Core.Model;
using VeyraUI.Core.Storage;
using VeyraUI.Core.Text;

namespace VeyraUI.Core.Recognition;

public enum TeachScope { ThisShortcut, SameExecutable, SameFolder }

public sealed record TeachInput(string? AppName, string? PublisherName, string? PlatformName, string? CategoryName, EntryKind? Kind, long? FolderId, TeachScope Scope = TeachScope.ThisShortcut);

/// <summary>Turns "this shortcut is X" into a persistent rule, creating missing publisher/platform/category/app entries.</summary>
public static class Teaching
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static UserRule Teach(IStore store, ShortcutFacts facts, TeachInput input, DateTimeOffset now)
    {
        if (input.AppName == null && input.PublisherName == null && input.PlatformName == null && input.CategoryName == null && input.FolderId == null)
            throw new ArgumentException("A rule needs at least an app, publisher, platform, category or folder.");

        UserRule? rule = null;
        store.InTransaction(() =>
        {
            if (input.FolderId is { } fid && store.Folders.Get(fid) == null) throw new VeyraUIException(VeyraUIError.FolderNotFound, "Folder not found.");

            var (pub, plat, cat, app) = ResolveEntities(store, input.AppName, input.PublisherName, input.PlatformName, input.CategoryName, now);

            var conditions = ConditionsFor(facts, input.Scope);
            var label = input.AppName ?? input.PublisherName ?? input.PlatformName ?? input.CategoryName ?? facts.FileName;
            rule = store.UserRules.Add(new UserRule(0, $"{label} ({facts.FileName})", JsonSerializer.Serialize(conditions, Json), pub, plat, cat, app, input.FolderId, input.Kind?.ToString(), now));
        });
        return rule!;
    }

    /// <summary>Finds the named records, creating the missing ones.</summary>
    internal static (long? Publisher, long? Platform, long? Category, long? App) ResolveEntities(
        IStore store, string? appName, string? publisherName, string? platformName, string? categoryName, DateTimeOffset now)
    {
        long? pub = publisherName == null ? null : (store.Publishers.FindByName(publisherName) ?? store.Publishers.Add(new Publisher(0, publisherName.Trim(), Sources.User, null, now))).Id;
        long? plat = platformName == null ? null : (store.Platforms.FindByName(platformName) ?? store.Platforms.Add(new Platform(0, platformName.Trim(), null, Sources.User, null, now))).Id;
        long? cat = categoryName == null ? null : (store.Categories.FindByName(categoryName) ?? store.Categories.Add(new Category(0, categoryName.Trim(), Sources.User, null, now))).Id;
        long? app = null;
        if (appName != null)
        {
            var existing = store.Apps.FindByName(appName).FirstOrDefault(a => a.PublisherId == pub && a.PlatformId == plat);
            app = (existing ?? store.Apps.Add(new AppEntry(0, appName.Trim(), pub, plat, cat, Sources.User, null, now))).Id;
        }
        return (pub, plat, cat, app);
    }

    public static List<Condition> ConditionsFor(ShortcutFacts f, TeachScope scope)
    {
        var target = f.Get("targetPath");
        switch (scope)
        {
            case TeachScope.SameExecutable when target != null:
                return [new Condition { Field = "targetPath", Op = "equals", Value = target }];
            case TeachScope.SameFolder when target != null:
                var dir = target[..Math.Max(target.LastIndexOf('\\'), 0)];
                if (dir.Length > 3) return [new Condition { Field = "targetPath", Op = "startsWith", Value = dir + "\\" }];
                break;
        }
        return [new Condition { Field = "fingerprint", Op = "equals", Value = f.Fingerprint }];
    }

    public static IReadOnlyList<ResolvedUserRule> LoadRules(IStore store)
    {
        var result = new List<ResolvedUserRule>();
        foreach (var r in store.UserRules.List())
        {
            List<Condition> conditions;
            try { conditions = JsonSerializer.Deserialize<List<Condition>>(r.ConditionsJson, Json) ?? []; }
            catch (JsonException) { continue; }   // a damaged rule must never break classification
            EntryKind? kind = Enum.TryParse<EntryKind>(r.Kind, out var k) ? k : null;
            result.Add(new ResolvedUserRule(r.Id, r.Name, conditions,
                r.AppId is { } a ? store.Apps.Get(a)?.Name : null,
                r.PublisherId is { } p ? store.Publishers.Get(p)?.Name : null,
                r.PlatformId is { } pl ? store.Platforms.Get(pl)?.Name : null,
                r.CategoryId is { } c ? store.Categories.Get(c)?.Name : null,
                kind, r.FolderId));
        }
        return result;
    }
}
