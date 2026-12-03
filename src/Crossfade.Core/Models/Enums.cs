namespace Crossfade.Core.Models;

public enum Theme
{
    Dark,
    Light,
    System,
}

public enum EmailSecurity
{
    Auto,
    SslOnConnect,
    StartTls,
    None,
}

public enum ConnectionStatus
{
    Ok,

    // The provider no longer accepts the stored sign-in; the user has to connect again.
    NeedsReconnect,
}

public enum LinkState
{
    // Just created: the first sync waits until the user has seen the preview and started it.
    Preview,
    Active,
}

public enum SongState
{
    Active,

    // Removed on one side, so removed everywhere. Can be restored from the history.
    Removed,
}

// How a song's track on a side was found.
public enum MatchKind
{
    // The song was already in that playlist.
    Origin,

    // Same ISRC.
    Isrc,

    // A search; Confidence says how sure.
    Search,

    // Picked by the user.
    Manual,

    // No result at all.
    NotFound,
}

public enum SyncEventKind
{
    Linked,
    FirstSync,
    Added,
    Removed,
    Restored,
    Replaced,
    NotFound,
    Error,
    QuotaWait,
}

public enum NoticeKind
{
    // A connection's sign-in was refused; ConnectionId says which.
    Reconnect,

    // A link failed several syncs in a row; LinkId says which.
    LinkFailing,
}
