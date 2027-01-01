namespace VeyraUI.Core.Folders;

public sealed record TemplateFolder(string Name, IReadOnlyList<TemplateFolder> Children)
{
    public TemplateFolder(string name, params string[] children) : this(name, children.Select(c => new TemplateFolder(c, Array.Empty<TemplateFolder>())).ToList()) { }
}

public sealed record FolderTemplate(string Id, string DisplayName, IReadOnlyList<TemplateFolder> Roots)
{
    /// <summary>Total number of folders in the template (all levels).</summary>
    public int NodeCount => Count(Roots);
    private static int Count(IReadOnlyList<TemplateFolder> items) => items.Sum(i => 1 + Count(i.Children));
}

/// <summary>
/// First-run example structures. Generic folder names use "first letter upper-case only";
/// platform/publisher names keep their brand spelling (Epic Games, GOG Galaxy, Battle.net).
/// </summary>
public static class FolderTemplates
{
    public static FolderTemplate Empty => new("empty", "Empty", []);

    public static FolderTemplate Default(bool turkish) => turkish
        ? new FolderTemplate("default-tr", "Önerilen düzen",
        [
            new("Oyunlar", "Steam", "Epic Games", "Ubisoft Connect", "EA App", "Riot Games", "Xbox", "Battle.net", "GOG Galaxy", "Diğer oyunlar"),
            new("Programlar", "Adobe", "Microsoft", "Google", "Tasarım", "İnternet", "Video ve fotoğraf", "Geliştirme", "Yardımcı araçlar", "Ofis", "İletişim", "Medya", "Donanım", "Güvenlik", "Web uygulamaları"),
            new("Kişisel", "Belgeler", "Diğer"),
        ])
        : new FolderTemplate("default-en", "Suggested layout",
        [
            new("Games", "Steam", "Epic Games", "Ubisoft Connect", "EA App", "Riot Games", "Xbox", "Battle.net", "GOG Galaxy", "Other games"),
            new("Programs", "Adobe", "Microsoft", "Google", "Design", "Internet", "Video and photo", "Development", "Utilities", "Office", "Communication", "Media", "Hardware", "Security", "Web apps"),
            new("Personal", "Documents", "Other"),
        ]);
}
