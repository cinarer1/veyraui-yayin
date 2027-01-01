namespace VeyraUI.Core;

/// <summary>Business-rule violations. The code (not the message) is what the UI localises.</summary>
public enum VeyraUIError
{
    InvalidName, DuplicateName, FolderNotFound, ShortcutNotFound, CycleDetected,
    FolderNotEmpty, TooDeep, PathTooLong, ReorderMismatch,
    EntityNotFound, EntityInUse, InvalidRuleFile, InvalidArchive,
}

public sealed class VeyraUIException(VeyraUIError code, string message) : Exception(message)
{
    public VeyraUIError Code { get; } = code;
}

public enum StoreError { UniqueViolation, ForeignKeyViolation, NotFound, DatabaseNewerThanApp, Corrupt, Other }

public sealed class StoreException(StoreError kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public StoreError Kind { get; } = kind;
}
