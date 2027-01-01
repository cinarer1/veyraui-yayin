namespace VeyraUI.Core.Safety;

/// <summary>Deletes a whole folder tree that WE created (temp folders, test data). Clears read-only/hidden flags first: folders with a custom icon are read-only by design.</summary>
public static class SafeDelete
{
    public static void Tree(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var d in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories).Append(directory))
            try { File.SetAttributes(d, FileAttributes.Normal); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var f in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Directory.Delete(directory, recursive: true);
    }
}
