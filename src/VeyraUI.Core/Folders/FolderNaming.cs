using VeyraUI.Core.Text;

namespace VeyraUI.Core.Folders;

public static class FolderNaming
{
    public const int MaxLength = 80;

    private static readonly char[] InvalidChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Clean(string? name) => Names.Collapse(name);

    /// <summary>Returns null when the name is a valid Windows folder name, otherwise a short reason.</summary>
    public static string? Problem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Name is empty.";
        if (name.Length > MaxLength) return $"Name is longer than {MaxLength} characters.";
        if (name.Any(c => c < 32 || InvalidChars.Contains(c))) return "Name contains a character Windows does not allow: < > : \" / \\ | ? *";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Name cannot end with a dot or a space.";
        if (name.StartsWith(' ')) return "Name cannot start with a space.";
        var stem = name.Split('.')[0].TrimEnd(' ');
        if (Reserved.Contains(stem)) return $"'{stem}' is a reserved Windows device name.";
        return null;
    }

    public static void Validate(string? name)
    {
        var p = Problem(name);
        if (p != null) throw new VeyraUIException(VeyraUIError.InvalidName, p);
    }
}
