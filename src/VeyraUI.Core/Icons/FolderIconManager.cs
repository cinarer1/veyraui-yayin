using VeyraUI.Core.Folders;
using VeyraUI.Core.Imaging;
using VeyraUI.Core.Settings;
using VeyraUI.Core.Storage;

namespace VeyraUI.Core.Icons;

public sealed record IconRepairSummary(int Applied, int SkippedNoFolderOnDisk, IReadOnlyList<string> Failures);

/// <summary>Ties logos (database + asset store) to real folder icons on disk.</summary>
public sealed class FolderIconManager(IStore store, AssetStore assets, FolderIconService icons, string desktopRoot)
{
    private readonly FolderService _folders = new(store);

    /// <summary>Validates and stores the logo, links it to the folder, and (if the folder exists on disk) applies the icon.</summary>
    public bool SetFromImage(long folderId, byte[] imageBytes, string fileName, FolderIconStyle style)
    {
        var logo = ImageLoader.Load(imageBytes);   // throws for unreadable/unsupported images BEFORE anything is stored
        var asset = assets.Add(imageBytes, "logo", fileName);
        var node = store.Folders.Get(folderId) ?? throw new VeyraUIException(VeyraUIError.FolderNotFound, "Folder not found.");
        store.Folders.Update(node with { IconAssetId = asset.Id });
        return ApplyToDisk(folderId, logo, style);
    }

    public void Clear(long folderId)
    {
        var node = store.Folders.Get(folderId) ?? throw new VeyraUIException(VeyraUIError.FolderNotFound, "Folder not found.");
        store.Folders.Update(node with { IconAssetId = null });
        var path = _folders.GetFullPath(desktopRoot, folderId);
        if (Directory.Exists(path)) icons.Remove(path);
    }

    /// <summary>Rebuilds every folder icon from the stored originals (after a restore, a copy to another PC, or a damaged icon).</summary>
    public IconRepairSummary Repair(FolderIconStyle style)
    {
        int applied = 0, skipped = 0; var failures = new List<string>();
        foreach (var f in store.Folders.List().Where(f => f.IconAssetId != null))
        {
            try
            {
                var asset = store.Assets.Get(f.IconAssetId!.Value);
                if (asset == null) { failures.Add($"{f.Name}: logo record missing"); continue; }
                var logo = ImageLoader.Load(assets.Read(asset));
                if (ApplyToDisk(f.Id, logo, style)) applied++; else skipped++;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or VeyraUIException)
            { failures.Add($"{f.Name}: {e.Message}"); }
        }
        return new IconRepairSummary(applied, skipped, failures);
    }

    private bool ApplyToDisk(long folderId, RgbaImage logo, FolderIconStyle style)
    {
        var path = _folders.GetFullPath(desktopRoot, folderId);
        if (!Directory.Exists(path)) return false;
        icons.Apply(path, FolderIconRenderer.BuildIco(logo, style));
        return true;
    }
}
