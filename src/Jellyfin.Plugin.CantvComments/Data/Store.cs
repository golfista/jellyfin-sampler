using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.CantvComments.Data;

public sealed record CommentRow(
    long Id,
    string MediaKey,
    string? EpisodeKey,
    string UserId,
    long? ParentId,
    string Body,
    long? TimestampTicks,
    bool IsSpoiler,
    bool IsNsfw,
    string CreatedAt,
    string? EditedAt,
    int EditCount,
    string? DeletedAt,
    string? PinnedAt = null,
    bool ShowRating = true);

public sealed record EditRow(int Version, string Body, bool IsSpoiler, bool IsNsfw, string CreatedAt);

public sealed record PrefsRow
{
    public string NsfwMode { get; init; } = "blur";

    public bool? EmbedImages { get; init; }

    public bool EmbedAdminAllow { get; init; }

    public bool BelowSeekbar { get; init; }

    public bool ProfilePrivate { get; init; }

    public bool HideHistory { get; init; }

    public bool HideNowWatching { get; init; }

    public bool HideBingeing { get; init; }

    public bool HideStats { get; init; }

    public bool HideRatings { get; init; }

    public bool HideTaste { get; init; }

    public bool HideComments { get; init; }

    public bool HideFavorites { get; init; }

    public bool HideSyncPlay { get; init; }

    public bool BlockInvites { get; init; }

    public bool HideSeekbar { get; init; }
}

public sealed record BanRow(string UserId, string BannedAt, string BannedBy, string? Reason, string? ExpiresAt);

/// <summary>All SQL lives here.</summary>
public sealed partial class Store
{
    private const string CommentCols =
        "id, media_key, episode_key, user_id, parent_id, body, timestamp_ticks, is_spoiler, is_nsfw, created_at, edited_at, edit_count, deleted_at, pinned_at, show_rating";

    private readonly CommentsDb _db;

    public Store(CommentsDb db) => _db = db;

    public static string Now() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static CommentRow ReadComment(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.GetString(3),
        r.IsDBNull(4) ? null : r.GetInt64(4),
        r.GetString(5),
        r.IsDBNull(6) ? null : r.GetInt64(6),
        r.GetInt64(7) != 0,
        r.GetInt64(8) != 0,
        r.GetString(9),
        r.IsDBNull(10) ? null : r.GetString(10),
        (int)r.GetInt64(11),
        r.IsDBNull(12) ? null : r.GetString(12),
        r.IsDBNull(13) ? null : r.GetString(13),
        r.GetInt64(14) != 0);

    private static List<CommentRow> ReadComments(SqliteCommand cmd)
    {
        var list = new List<CommentRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadComment(r));
        }

        return list;
    }

    private static string InList(SqliteCommand cmd, string prefix, IEnumerable<object> values)
    {
        var names = new List<string>();
        var i = 0;
        foreach (var v in values)
        {
            var n = $"${prefix}{i++}";
            cmd.Parameters.AddWithValue(n, v);
            names.Add(n);
        }

        return names.Count == 0 ? "(NULL)" : "(" + string.Join(",", names) + ")";
    }

    // ---------------- comments ----------------

    /// <summary>
    /// Top-level comments of a thread. Soft-deleted ones are returned only when they still have live replies.
    /// sort: newest | oldest (cursor = created_at|id), timestamp (timestamp order, untimestamped first, no cursor).
    /// </summary>
    public List<CommentRow> ListTopLevel(string mediaKey, string? episodeKey, string sort, (string CreatedAt, long Id)? cursor, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var where = "media_key = $mk AND parent_id IS NULL " +
                    "AND (deleted_at IS NULL OR EXISTS (SELECT 1 FROM comments r WHERE r.parent_id = comments.id AND r.deleted_at IS NULL))";
        cmd.Parameters.AddWithValue("$mk", mediaKey);
        if (episodeKey is not null)
        {
            where += " AND episode_key = $ek";
            cmd.Parameters.AddWithValue("$ek", episodeKey);
        }

        // Pinned comments are listed separately (ListPinned) on the first page, so the cursor only walks the rest.
        if (sort != "timestamp")
        {
            where += " AND pinned_at IS NULL";
        }

        string order;
        switch (sort)
        {
            case "oldest":
                if (cursor is not null)
                {
                    where += " AND (created_at > $cc OR (created_at = $cc AND id > $ci))";
                }

                order = "created_at ASC, id ASC";
                break;
            case "timestamp":
                order = "CASE WHEN timestamp_ticks IS NULL THEN 0 ELSE 1 END, timestamp_ticks ASC, created_at ASC";
                cursor = null;
                break;
            default:
                if (cursor is not null)
                {
                    where += " AND (created_at < $cc OR (created_at = $cc AND id < $ci))";
                }

                order = "created_at DESC, id DESC";
                break;
        }

        if (cursor is not null)
        {
            cmd.Parameters.AddWithValue("$cc", cursor.Value.CreatedAt);
            cmd.Parameters.AddWithValue("$ci", cursor.Value.Id);
        }

        cmd.CommandText = $"SELECT {CommentCols} FROM comments WHERE {where} ORDER BY {order} LIMIT $lim";
        cmd.Parameters.AddWithValue("$lim", limit);
        return ReadComments(cmd);
    }

    /// <summary>
    /// "Top" order: likes minus dislikes, plus half a point per reaction and per live reply. Ties go to the newer one.
    /// Offset paging (scores move, so a key cursor wouldn't be stable either). Pinned ones are listed separately.
    /// </summary>
    public List<CommentRow> ListTop(string mediaKey, string? episodeKey, int offset, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var where = "media_key = $mk AND parent_id IS NULL AND pinned_at IS NULL " +
                    "AND (deleted_at IS NULL OR EXISTS (SELECT 1 FROM comments r WHERE r.parent_id = comments.id AND r.deleted_at IS NULL))";
        cmd.Parameters.AddWithValue("$mk", mediaKey);
        if (episodeKey is not null)
        {
            where += " AND episode_key = $ek";
            cmd.Parameters.AddWithValue("$ek", episodeKey);
        }

        cmd.CommandText = $"""
            SELECT {CommentCols} FROM comments WHERE {where}
            ORDER BY (CASE WHEN deleted_at IS NULL THEN 0 ELSE 1 END),
                     ((SELECT COALESCE(SUM(v.value), 0) FROM comment_votes v WHERE v.comment_id = comments.id)
                      + 0.5 * (SELECT COUNT(*) FROM reactions x WHERE x.comment_id = comments.id)
                      + 0.5 * (SELECT COUNT(*) FROM comments y WHERE y.parent_id = comments.id AND y.deleted_at IS NULL)) DESC,
                     created_at DESC, id DESC
            LIMIT $lim OFFSET $off
            """;
        cmd.Parameters.AddWithValue("$lim", limit);
        cmd.Parameters.AddWithValue("$off", offset);
        return ReadComments(cmd);
    }

    public List<CommentRow> ListPinned(string mediaKey, string? episodeKey)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {CommentCols} FROM comments WHERE media_key = $mk AND parent_id IS NULL AND deleted_at IS NULL AND pinned_at IS NOT NULL"
                          + (episodeKey is null ? string.Empty : " AND episode_key = $ek") + " ORDER BY pinned_at DESC LIMIT 20";
        cmd.Parameters.AddWithValue("$mk", mediaKey);
        if (episodeKey is not null)
        {
            cmd.Parameters.AddWithValue("$ek", episodeKey);
        }

        return ReadComments(cmd);
    }

    public void SetPinned(long id, string? byUserId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = byUserId is null
            ? "UPDATE comments SET pinned_at = NULL, pinned_by = NULL WHERE id = $id"
            : "UPDATE comments SET pinned_at = $now, pinned_by = $by WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        if (byUserId is not null)
        {
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.Parameters.AddWithValue("$by", byUserId);
        }

        cmd.ExecuteNonQuery();
    }

    public List<CommentRow> ListReplies(IReadOnlyCollection<long> parentIds)
    {
        if (parentIds.Count == 0)
        {
            return [];
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        // Whole reply trees (replies to replies too). Deleted replies are kept so the tree stays connected;
        // the service shows them as "[deleted]" only when something live hangs under them.
        var inList = InList(cmd, "p", parentIds.Cast<object>());
        cmd.CommandText = $"""
            WITH RECURSIVE tree(id) AS (
              SELECT id FROM comments WHERE parent_id IN {inList}
              UNION ALL
              SELECT c.id FROM comments c JOIN tree t ON c.parent_id = t.id
            )
            SELECT {CommentCols} FROM comments WHERE id IN (SELECT id FROM tree) ORDER BY created_at ASC, id ASC LIMIT 5000
            """;
        return ReadComments(cmd);
    }

    public CommentRow? GetComment(long id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {CommentCols} FROM comments WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        return ReadComments(cmd).FirstOrDefault();
    }

    public List<CommentRow> ListByUser(string userId, (string CreatedAt, long Id)? cursor, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var where = "user_id = $u AND deleted_at IS NULL";
        if (cursor is not null)
        {
            where += " AND (created_at < $cc OR (created_at = $cc AND id < $ci))";
            cmd.Parameters.AddWithValue("$cc", cursor.Value.CreatedAt);
            cmd.Parameters.AddWithValue("$ci", cursor.Value.Id);
        }

        cmd.CommandText = $"SELECT {CommentCols} FROM comments WHERE {where} ORDER BY created_at DESC, id DESC LIMIT $lim";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$lim", limit);
        return ReadComments(cmd);
    }

    public long InsertComment(string mediaKey, string? episodeKey, string userId, long? parentId, string body, long? timestampTicks, bool isSpoiler, bool isNsfw, bool isFallbackKey, bool showRating = true)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO comments (media_key, episode_key, user_id, parent_id, body, timestamp_ticks, is_spoiler, is_nsfw, created_at, is_fallback_key, show_rating)
            VALUES ($mk, $ek, $u, $p, $b, $t, $s, $n, $now, $fb, $sr);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$mk", mediaKey);
        cmd.Parameters.AddWithValue("$ek", (object?)episodeKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$p", (object?)parentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$b", body);
        cmd.Parameters.AddWithValue("$t", (object?)timestampTicks ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$s", isSpoiler ? 1 : 0);
        cmd.Parameters.AddWithValue("$n", isNsfw ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$fb", isFallbackKey ? 1 : 0);
        cmd.Parameters.AddWithValue("$sr", showRating ? 1 : 0);
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>Saves the current version into comment_edits, then applies the new one. Unlimited edits.</summary>
    public void EditComment(long id, string body, bool isSpoiler, bool isNsfw, long? timestampTicks, bool setTimestamp)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO comment_edits (comment_id, version, body, is_spoiler, is_nsfw, created_at)
                SELECT id, edit_count + 1, body, is_spoiler, is_nsfw, COALESCE(edited_at, created_at) FROM comments WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE comments SET body = $b, is_spoiler = $s, is_nsfw = $n, edited_at = $now, edit_count = edit_count + 1"
                              + (setTimestamp ? ", timestamp_ticks = $t" : string.Empty) + " WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$b", body);
            cmd.Parameters.AddWithValue("$s", isSpoiler ? 1 : 0);
            cmd.Parameters.AddWithValue("$n", isNsfw ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", Now());
            if (setTimestamp)
            {
                cmd.Parameters.AddWithValue("$t", (object?)timestampTicks ?? DBNull.Value);
            }

            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public void SetShowRating(long id, bool show)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE comments SET show_rating = $s WHERE id = $id";
        cmd.Parameters.AddWithValue("$s", show ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Flag-only change by a moderator (e.g. marking NSFW) — also recorded as a version.</summary>
    public void SetNsfw(long id, bool isNsfw)
    {
        var row = GetComment(id) ?? throw new KeyNotFoundException();
        EditComment(id, row.Body, row.IsSpoiler, isNsfw, row.TimestampTicks, setTimestamp: false);
    }

    public List<EditRow> History(long id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT version, body, is_spoiler, is_nsfw, created_at FROM comment_edits WHERE comment_id = $id ORDER BY version ASC";
        cmd.Parameters.AddWithValue("$id", id);
        var list = new List<EditRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new EditRow((int)r.GetInt64(0), r.GetString(1), r.GetInt64(2) != 0, r.GetInt64(3) != 0, r.GetString(4)));
        }

        return list;
    }

    public void SoftDelete(long id, string byUserId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE comments SET deleted_at = $now, deleted_by = $by WHERE id = $id AND deleted_at IS NULL";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$by", byUserId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public int CountRecentByUser(string userId, DateTime sinceUtc)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM comments WHERE user_id = $u AND created_at >= $since";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$since", sinceUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Live (non-deleted) top-level + reply counts per thread key, for card badges.</summary>
    public Dictionary<string, int> CountByMediaKeys(IReadOnlyCollection<string> keys)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (keys.Count == 0)
        {
            return result;
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var inList = InList(cmd, "k", keys);
        cmd.CommandText = $"SELECT media_key, COUNT(*) FROM comments WHERE media_key IN {inList} AND deleted_at IS NULL AND is_nsfw = 0 GROUP BY media_key";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result[r.GetString(0)] = (int)r.GetInt64(1);
        }

        return result;
    }

    // ---------------- reactions ----------------

    public void SetReaction(long commentId, string userId, string emoji)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO reactions (comment_id, user_id, emoji, created_at) VALUES ($c, $u, $e, $now)
            ON CONFLICT (comment_id, user_id) DO UPDATE SET emoji = excluded.emoji, created_at = excluded.created_at
            """;
        cmd.Parameters.AddWithValue("$c", commentId);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$e", emoji);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public void RemoveReaction(long commentId, string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM reactions WHERE comment_id = $c AND user_id = $u";
        cmd.Parameters.AddWithValue("$c", commentId);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>(counts per comment per emoji, the viewer's own reaction per comment).</summary>
    public (Dictionary<long, Dictionary<string, int>> Counts, Dictionary<long, string> Mine) Reactions(IReadOnlyCollection<long> ids, string viewerId)
    {
        var counts = new Dictionary<long, Dictionary<string, int>>();
        var mine = new Dictionary<long, string>();
        if (ids.Count == 0)
        {
            return (counts, mine);
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var inList = InList(cmd, "i", ids.Cast<object>());
        cmd.CommandText = $"SELECT comment_id, user_id, emoji FROM reactions WHERE comment_id IN {inList}";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetInt64(0);
            var emoji = r.GetString(2);
            if (!counts.TryGetValue(id, out var d))
            {
                counts[id] = d = [];
            }

            d[emoji] = d.GetValueOrDefault(emoji) + 1;
            if (r.GetString(1) == viewerId)
            {
                mine[id] = emoji;
            }
        }

        return (counts, mine);
    }

    /// <summary>A user's comment totals: live comments, reactions and likes received, and their most-reacted comment.</summary>
    public (int Comments, int Reactions, int Likes, long? TopId) CommentStats(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
              (SELECT COUNT(*) FROM comments WHERE user_id = $u AND deleted_at IS NULL),
              (SELECT COUNT(*) FROM reactions r JOIN comments m ON m.id = r.comment_id WHERE m.user_id = $u AND m.deleted_at IS NULL AND r.user_id <> $u),
              (SELECT COUNT(*) FROM comment_votes v JOIN comments m ON m.id = v.comment_id WHERE m.user_id = $u AND m.deleted_at IS NULL AND v.value = 1 AND v.user_id <> $u),
              (SELECT m.id FROM comments m WHERE m.user_id = $u AND m.deleted_at IS NULL
                 ORDER BY (SELECT COUNT(*) FROM reactions r WHERE r.comment_id = m.id)
                        + (SELECT COALESCE(SUM(value), 0) FROM comment_votes v WHERE v.comment_id = m.id) DESC, m.created_at DESC LIMIT 1)
            """;
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        r.Read();
        return ((int)r.GetInt64(0), (int)r.GetInt64(1), (int)r.GetInt64(2), r.IsDBNull(3) ? null : r.GetInt64(3));
    }

    // ---------------- votes ----------------

    public void SetVote(long commentId, string userId, int value)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        if (value == 0)
        {
            cmd.CommandText = "DELETE FROM comment_votes WHERE comment_id = $c AND user_id = $u";
        }
        else
        {
            cmd.CommandText = """
                INSERT INTO comment_votes (comment_id, user_id, value, created_at) VALUES ($c, $u, $v, $now)
                ON CONFLICT (comment_id, user_id) DO UPDATE SET value = excluded.value, created_at = excluded.created_at
                """;
            cmd.Parameters.AddWithValue("$v", value);
            cmd.Parameters.AddWithValue("$now", Now());
        }

        cmd.Parameters.AddWithValue("$c", commentId);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>(likes, dislikes) per comment, and the viewer's own vote per comment.</summary>
    public (Dictionary<long, (int Up, int Down)> Counts, Dictionary<long, int> Mine) Votes(IReadOnlyCollection<long> ids, string viewerId)
    {
        var counts = new Dictionary<long, (int, int)>();
        var mine = new Dictionary<long, int>();
        if (ids.Count == 0)
        {
            return (counts, mine);
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var inList = InList(cmd, "i", ids.Cast<object>());
        cmd.CommandText = $"SELECT comment_id, user_id, value FROM comment_votes WHERE comment_id IN {inList}";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetInt64(0);
            var v = (int)r.GetInt64(2);
            var (up, down) = counts.GetValueOrDefault(id);
            counts[id] = v > 0 ? (up + 1, down) : (up, down + 1);
            if (r.GetString(1) == viewerId)
            {
                mine[id] = v;
            }
        }

        return (counts, mine);
    }

    // ---------------- reveals ----------------

    public void AddReveal(long commentId, string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO comment_reveals (comment_id, user_id, revealed_at) VALUES ($c, $u, $now)";
        cmd.Parameters.AddWithValue("$c", commentId);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public HashSet<long> Revealed(IReadOnlyCollection<long> ids, string userId)
    {
        var set = new HashSet<long>();
        if (ids.Count == 0)
        {
            return set;
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var inList = InList(cmd, "i", ids.Cast<object>());
        cmd.CommandText = $"SELECT comment_id FROM comment_reveals WHERE user_id = $u AND comment_id IN {inList}";
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            set.Add(r.GetInt64(0));
        }

        return set;
    }

    // ---------------- ratings ----------------

    public int? GetRating(string key, string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM ratings WHERE media_key = $k AND user_id = $u";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$u", userId);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt32(v, CultureInfo.InvariantCulture);
    }

    public void SetRating(string key, string userId, int value)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ratings (media_key, user_id, value, created_at, updated_at) VALUES ($k, $u, $v, $now, $now)
            ON CONFLICT (media_key, user_id) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public void DeleteRating(string key, string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM ratings WHERE media_key = $k AND user_id = $u";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Ratings for (users × keys), keyed "userId|key".</summary>
    public Dictionary<string, int> RatingsFor(IReadOnlyCollection<string> userIds, IReadOnlyCollection<string> keys)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (userIds.Count == 0 || keys.Count == 0)
        {
            return result;
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var users = InList(cmd, "u", userIds);
        var ks = InList(cmd, "k", keys);
        cmd.CommandText = $"SELECT user_id, media_key, value FROM ratings WHERE user_id IN {users} AND media_key IN {ks}";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result[r.GetString(0) + "|" + r.GetString(1)] = (int)r.GetInt64(2);
        }

        return result;
    }

    /// <summary>How many people picked each tier for one key: [0] unused, [1] Ass … [4] I love it.</summary>
    public int[] RatingTiers(string key)
    {
        var tiers = new int[5];
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value, COUNT(*) FROM ratings WHERE media_key = $k GROUP BY value";
        cmd.Parameters.AddWithValue("$k", key);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var v = (int)r.GetInt64(0);
            if (v is >= 1 and <= 4)
            {
                tiers[v] = (int)r.GetInt64(1);
            }
        }

        return tiers;
    }

    // ---------------- taste: "Not interested" + change stamps ----------------

    /// <summary>Fired with the user id whenever their ratings or "Not interested" list change.</summary>
    public event Action<string>? TasteChanged;

    public void TouchTaste(string userId)
    {
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO taste_changes (user_id, changed_at) VALUES ($u, $now)
                ON CONFLICT (user_id) DO UPDATE SET changed_at = excluded.changed_at
                """;
            cmd.Parameters.AddWithValue("$u", userId);
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.ExecuteNonQuery();
        }

        TasteChanged?.Invoke(userId);
    }

    /// <summary>Users whose taste changed after `since` (ISO, same format as Now()), oldest first.</summary>
    public List<(string UserId, string ChangedAt)> TasteChangedSince(string since)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT user_id, changed_at FROM taste_changes WHERE changed_at > $s ORDER BY changed_at";
        cmd.Parameters.AddWithValue("$s", since);
        var list = new List<(string, string)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add((r.GetString(0), r.GetString(1)));
        }

        return list;
    }

    public void SetDismissed(string key, string userId, bool on)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = on
            ? "INSERT INTO dismissals (media_key, user_id, created_at) VALUES ($k, $u, $now) ON CONFLICT DO NOTHING"
            : "DELETE FROM dismissals WHERE media_key = $k AND user_id = $u";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public bool IsDismissed(string key, string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM dismissals WHERE media_key = $k AND user_id = $u";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$u", userId);
        return cmd.ExecuteScalar() is not null;
    }

    /// <summary>A user's "Not interested" titles, newest first.</summary>
    public List<(string Key, string CreatedAt)> DismissalsOf(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT media_key, created_at FROM dismissals WHERE user_id = $u ORDER BY created_at DESC";
        cmd.Parameters.AddWithValue("$u", userId);
        var list = new List<(string, string)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add((r.GetString(0), r.GetString(1)));
        }

        return list;
    }

    /// <summary>Server-wide average (1–4) and count for one key.</summary>
    public (double? Avg, int Count) RatingSummary(string key)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT AVG(value), COUNT(*) FROM ratings WHERE media_key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        using var r = cmd.ExecuteReader();
        r.Read();
        var count = (int)r.GetInt64(1);
        return (count == 0 || r.IsDBNull(0) ? null : r.GetDouble(0), count);
    }

    public (string Json, string FetchedAt)? GetExternal(string imdbId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT json, fetched_at FROM external_ratings WHERE imdb_id = $i";
        cmd.Parameters.AddWithValue("$i", imdbId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetString(1)) : null;
    }

    public void SaveExternal(string imdbId, string json)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO external_ratings (imdb_id, json, fetched_at) VALUES ($i, $j, $now)
            ON CONFLICT (imdb_id) DO UPDATE SET json = excluded.json, fetched_at = excluded.fetched_at
            """;
        cmd.Parameters.AddWithValue("$i", imdbId);
        cmd.Parameters.AddWithValue("$j", json);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    /// <summary>A user's ratings, newest first.</summary>
    public List<(string Key, int Value, string UpdatedAt)> RatingsOfUser(string userId, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT media_key, value, updated_at FROM ratings WHERE user_id = $u ORDER BY updated_at DESC LIMIT $lim";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$lim", limit);
        var list = new List<(string, int, string)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add((r.GetString(0), (int)r.GetInt64(1), r.GetString(2)));
        }

        return list;
    }

    // ---------------- prefs ----------------

    public PrefsRow GetPrefs(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT nsfw_mode, embed_images, embed_admin_allow, below_seekbar, profile_private, hide_history, hide_now_watching,
                   hide_bingeing, hide_stats, hide_ratings, hide_taste, hide_comments, hide_favorites, hide_syncplay, block_invites, hide_seekbar
            FROM user_prefs WHERE user_id = $u
            """;
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return new PrefsRow();
        }

        bool B(int i) => r.GetInt64(i) != 0;
        return new PrefsRow
        {
            NsfwMode = r.GetString(0),
            EmbedImages = r.IsDBNull(1) ? null : r.GetInt64(1) != 0,
            EmbedAdminAllow = B(2),
            BelowSeekbar = B(3),
            ProfilePrivate = B(4),
            HideHistory = B(5),
            HideNowWatching = B(6),
            HideBingeing = B(7),
            HideStats = B(8),
            HideRatings = B(9),
            HideTaste = B(10),
            HideComments = B(11),
            HideFavorites = B(12),
            HideSyncPlay = B(13),
            BlockInvites = B(14),
            HideSeekbar = B(15),
        };
    }

    public void SavePrefs(string userId, PrefsRow p)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO user_prefs (user_id, nsfw_mode, embed_images, embed_admin_allow, below_seekbar, profile_private, hide_history,
                hide_now_watching, hide_bingeing, hide_stats, hide_ratings, hide_taste, hide_comments, hide_favorites, hide_syncplay,
                block_invites, hide_seekbar, updated_at)
            VALUES ($u, $nm, $ei, $ea, $bs, $pp, $hh, $hn, $hb, $hs, $hr, $ht, $hc, $hf, $hy, $bi, $hsb, $now)
            ON CONFLICT (user_id) DO UPDATE SET nsfw_mode = excluded.nsfw_mode, embed_images = excluded.embed_images,
                embed_admin_allow = excluded.embed_admin_allow, below_seekbar = excluded.below_seekbar,
                profile_private = excluded.profile_private, hide_history = excluded.hide_history,
                hide_now_watching = excluded.hide_now_watching, hide_bingeing = excluded.hide_bingeing,
                hide_stats = excluded.hide_stats, hide_ratings = excluded.hide_ratings, hide_taste = excluded.hide_taste,
                hide_comments = excluded.hide_comments, hide_favorites = excluded.hide_favorites,
                hide_syncplay = excluded.hide_syncplay, block_invites = excluded.block_invites,
                hide_seekbar = excluded.hide_seekbar, updated_at = excluded.updated_at
            """;
        static int I(bool b) => b ? 1 : 0;
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$nm", p.NsfwMode);
        cmd.Parameters.AddWithValue("$ei", p.EmbedImages is null ? DBNull.Value : I(p.EmbedImages.Value));
        cmd.Parameters.AddWithValue("$ea", I(p.EmbedAdminAllow));
        cmd.Parameters.AddWithValue("$bs", I(p.BelowSeekbar));
        cmd.Parameters.AddWithValue("$pp", I(p.ProfilePrivate));
        cmd.Parameters.AddWithValue("$hh", I(p.HideHistory));
        cmd.Parameters.AddWithValue("$hn", I(p.HideNowWatching));
        cmd.Parameters.AddWithValue("$hb", I(p.HideBingeing));
        cmd.Parameters.AddWithValue("$hs", I(p.HideStats));
        cmd.Parameters.AddWithValue("$hr", I(p.HideRatings));
        cmd.Parameters.AddWithValue("$ht", I(p.HideTaste));
        cmd.Parameters.AddWithValue("$hc", I(p.HideComments));
        cmd.Parameters.AddWithValue("$hf", I(p.HideFavorites));
        cmd.Parameters.AddWithValue("$hy", I(p.HideSyncPlay));
        cmd.Parameters.AddWithValue("$bi", I(p.BlockInvites));
        cmd.Parameters.AddWithValue("$hsb", I(p.HideSeekbar));
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    // ---------------- moderation ----------------

    public BanRow? GetActiveBan(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT user_id, banned_at, banned_by, reason, expires_at FROM user_bans WHERE user_id = $u AND (expires_at IS NULL OR expires_at > $now)";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$now", Now());
        using var r = cmd.ExecuteReader();
        return r.Read()
            ? new BanRow(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4))
            : null;
    }

    public long InsertReport(long commentId, string reporterId, string reason, string? detail)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO reports (comment_id, reporter_id, reason, detail, created_at) VALUES ($c, $u, $r, $d, $now);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$c", commentId);
        cmd.Parameters.AddWithValue("$u", reporterId);
        cmd.Parameters.AddWithValue("$r", reason);
        cmd.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", Now());
        return (long)cmd.ExecuteScalar()!;
    }

    public sealed record ReportRow(long Id, long CommentId, string ReporterId, string Reason, string? Detail, string CreatedAt, string? ResolvedAt, string? Resolution);

    public List<ReportRow> ListReports(bool open, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, comment_id, reporter_id, reason, detail, created_at, resolved_at, resolution FROM reports WHERE "
                          + (open ? "resolved_at IS NULL" : "resolved_at IS NOT NULL") + " ORDER BY id DESC LIMIT $lim";
        cmd.Parameters.AddWithValue("$lim", limit);
        var list = new List<ReportRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ReportRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)));
        }

        return list;
    }

    public ReportRow? GetReport(long id) => ListReportsWhere("id = $id", ("$id", id)).FirstOrDefault();

    private List<ReportRow> ListReportsWhere(string where, (string, object) p)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT id, comment_id, reporter_id, reason, detail, created_at, resolved_at, resolution FROM reports WHERE {where}";
        cmd.Parameters.AddWithValue(p.Item1, p.Item2);
        var list = new List<ReportRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ReportRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)));
        }

        return list;
    }

    /// <summary>Resolves every open report on the same comment at once.</summary>
    public void ResolveReportsForComment(long commentId, string by, string resolution)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE reports SET resolved_at = $now, resolved_by = $by, resolution = $res WHERE comment_id = $c AND resolved_at IS NULL";
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$by", by);
        cmd.Parameters.AddWithValue("$res", resolution);
        cmd.Parameters.AddWithValue("$c", commentId);
        cmd.ExecuteNonQuery();
    }

    public void Ban(string userId, string by, string? reason, DateTime? expiresUtc)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO user_bans (user_id, banned_at, banned_by, reason, expires_at) VALUES ($u, $now, $by, $r, $e)
            ON CONFLICT (user_id) DO UPDATE SET banned_at = excluded.banned_at, banned_by = excluded.banned_by, reason = excluded.reason, expires_at = excluded.expires_at
            """;
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$by", by);
        cmd.Parameters.AddWithValue("$r", (object?)reason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$e", expiresUtc is null ? DBNull.Value : expiresUtc.Value.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public void Unban(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM user_bans WHERE user_id = $u";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.ExecuteNonQuery();
    }

    public List<CommentRow> Search(string q, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {CommentCols} FROM comments WHERE body LIKE $q ESCAPE '\\' ORDER BY created_at DESC LIMIT $lim";
        var esc = q.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
        cmd.Parameters.AddWithValue("$q", "%" + esc + "%");
        cmd.Parameters.AddWithValue("$lim", limit);
        return ReadComments(cmd);
    }

    public void Log(string actorId, string action, string? target, string? detail)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO moderation_log (at, actor_id, action, target, detail) VALUES ($now, $a, $act, $t, $d)";
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$a", actorId);
        cmd.Parameters.AddWithValue("$act", action);
        cmd.Parameters.AddWithValue("$t", (object?)target ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
