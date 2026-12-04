using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.CantvComments.Api;

public sealed class CommentDto
{
    public long Id { get; set; }

    public string MediaKey { get; set; } = string.Empty;

    public string? EpisodeKey { get; set; }

    public long? ParentId { get; set; }

    public string UserId { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    /// <summary>The author's own rating, 1 Ass · 2 Bad · 3 I like it · 4 I love it: episode → season → series (or the movie). Null if they hid it on this comment.</summary>
    public int? AuthorRating { get; set; }

    public bool ShowRating { get; set; } = true;

    /// <summary>Null when blurred or deleted: the text is never sent to a viewer who shouldn't see it.</summary>
    public string? Body { get; set; }

    public long? TimestampTicks { get; set; }

    public bool IsSpoiler { get; set; }

    public bool IsNsfw { get; set; }

    public string CreatedAt { get; set; } = string.Empty;

    public string? EditedAt { get; set; }

    public int EditCount { get; set; }

    public bool Deleted { get; set; }

    public Dictionary<string, int> Reactions { get; set; } = [];

    public string? MyReaction { get; set; }

    public int Likes { get; set; }

    public int Dislikes { get; set; }

    /// <summary>1 = liked, -1 = disliked, 0 = neither.</summary>
    public int MyVote { get; set; }

    public bool Blurred { get; set; }

    /// <summary>not_watched | future_timestamp | nsfw | manual_spoiler, or null.</summary>
    public string? BlurReason { get; set; }

    public bool IsPinned { get; set; }

    public bool IsMine { get; set; }

    public bool CanEdit { get; set; }

    public bool CanDelete { get; set; }

    public int ReplyCount { get; set; }

    /// <summary>True when replies were withheld because the parent is spoiler-gated for this viewer.</summary>
    public bool RepliesHidden { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CommentDto>? Replies { get; set; }
}

public sealed class ThreadDto
{
    public List<CommentDto> Items { get; set; } = [];

    public string? NextCursor { get; set; }

    /// <summary>Library item id for each movie/episode key referenced on this page (for trickplay previews and seeking).</summary>
    public Dictionary<string, string> ItemIds { get; set; } = [];
}

public sealed class PostCommentRequest
{
    public string? EpisodeKey { get; set; }

    public long? ParentId { get; set; }

    public string Body { get; set; } = string.Empty;

    public long? TimestampTicks { get; set; }

    public bool IsSpoiler { get; set; }

    public bool IsNsfw { get; set; }

    /// <summary>Show the author's star rating next to their name on this comment (default true).</summary>
    public bool ShowRating { get; set; } = true;
}

public sealed class EditCommentRequest
{
    public string? Body { get; set; }

    public bool? IsSpoiler { get; set; }

    public bool? IsNsfw { get; set; }

    /// <summary>Set ClearTimestamp to remove it; set TimestampTicks to change it.</summary>
    public long? TimestampTicks { get; set; }

    public bool ClearTimestamp { get; set; }

    public bool? ShowRating { get; set; }
}

public sealed class VoteRequest
{
    /// <summary>1 like, -1 dislike, 0 remove.</summary>
    public int Value { get; set; }
}

public sealed class ReactRequest
{
    public string Emoji { get; set; } = string.Empty;
}

public sealed class ReportRequest
{
    public string Reason { get; set; } = string.Empty;

    public string? Detail { get; set; }
}

public sealed class RatingRequest
{
    public int Value { get; set; }
}

public sealed class EditVersionDto
{
    public int Version { get; set; }

    public string Body { get; set; } = string.Empty;

    public bool IsSpoiler { get; set; }

    public bool IsNsfw { get; set; }

    public string CreatedAt { get; set; } = string.Empty;

    public bool Current { get; set; }
}

public sealed class PrefsDto
{
    /// <summary>hide | blur | show</summary>
    public string NsfwMode { get; set; } = "blur";

    public bool EmbedImages { get; set; } = true;

    public bool BelowSeekbar { get; set; }

    public bool ProfilePrivate { get; set; }

    public bool HideHistory { get; set; }

    public bool HideNowWatching { get; set; }

    public bool HideBingeing { get; set; }

    public bool HideStats { get; set; }

    public bool HideRatings { get; set; }

    public bool HideTaste { get; set; }

    public bool HideComments { get; set; }

    public bool HideFavorites { get; set; }

    public bool HideSyncPlay { get; set; }

    public bool BlockInvites { get; set; }

    /// <summary>Don't show comment avatars on the player's seek bar at all.</summary>
    public bool HideSeekbar { get; set; }
}

public sealed class MeDto
{
    public string UserId { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public bool IsAdmin { get; set; }

    public bool IsRestricted { get; set; }

    public bool IsReadOnly { get; set; }

    public bool CanWrite { get; set; }

    public object? Ban { get; set; }

    public PrefsDto Prefs { get; set; } = new();

    /// <summary>Settings the user can't change (restricted accounts): nsfwMode, embedImages.</summary>
    public List<string> LockedPrefs { get; set; } = [];

    public string EmbedMode { get; set; } = "all";

    public string[] EmbedAllowlist { get; set; } = [];

    public string[] ReactionSet { get; set; } = [];

    public int MaxBodyLength { get; set; }

    public string Version { get; set; } = string.Empty;

    /// <summary>Capabilities clients can test for: "leadIn" (0.4.19), "clipMaster" (0.4.20, GET cantv/clips/master).</summary>
    public string[] Features { get; set; } = [];
}

public sealed class KeyDto
{
    public string Key { get; set; } = string.Empty;

    public bool IsFallbackKey { get; set; }

    public string Kind { get; set; } = string.Empty;

    /// <summary>The comment thread this item belongs to (series key for seasons/episodes).</summary>
    public string ThreadKey { get; set; } = string.Empty;

    public string? SeasonKey { get; set; }

    public string? EpisodeKey { get; set; }
}

public sealed class ErrorDto
{
    public ErrorDto(string error, string message)
    {
        Error = error;
        Message = message;
    }

    public string Error { get; }

    public string Message { get; }
}
