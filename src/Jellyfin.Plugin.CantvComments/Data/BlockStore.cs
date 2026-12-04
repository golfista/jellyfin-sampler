namespace Jellyfin.Plugin.CantvComments.Data;

/// <summary>One person the viewer blocked.</summary>
public sealed record BlockRow(string UserId, string At);

/// <summary>
/// Per-viewer blocks (0.5.31, App Store guideline 1.2 via Selfish): the blocker never sees the blocked person's comments or
/// replies, in threads or counts. Nobody else is affected and the blocked person is never told. Rows go when either account
/// is deleted (DeleteUserData).
/// </summary>
public sealed partial class Store
{
    public List<BlockRow> BlocksOf(string blockerId)
    {
        var list = new List<BlockRow>();
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT blocked_id, created_at FROM user_blocks WHERE blocker_id = $u ORDER BY created_at DESC";
        cmd.Parameters.AddWithValue("$u", blockerId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new BlockRow(r.GetString(0), r.GetString(1)));
        }

        return list;
    }

    public HashSet<string> BlockedIds(string blockerId)
        => BlocksOf(blockerId).Select(b => b.UserId).ToHashSet(StringComparer.Ordinal);

    public void Block(string blockerId, string blockedId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO user_blocks (blocker_id, blocked_id, created_at) VALUES ($a, $b, $now)";
        cmd.Parameters.AddWithValue("$a", blockerId);
        cmd.Parameters.AddWithValue("$b", blockedId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public void Unblock(string blockerId, string blockedId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM user_blocks WHERE blocker_id = $a AND blocked_id = $b";
        cmd.Parameters.AddWithValue("$a", blockerId);
        cmd.Parameters.AddWithValue("$b", blockedId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Comment counts per media key, leaving out comments by <paramref name="blocked"/> (the viewer's blocks).</summary>
    public Dictionary<string, int> CountByMediaKeys(IReadOnlyCollection<string> keys, IReadOnlyCollection<string> blocked)
    {
        if (blocked.Count == 0)
        {
            return CountByMediaKeys(keys);
        }

        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (keys.Count == 0)
        {
            return result;
        }

        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        var inKeys = InList(cmd, "k", keys);
        var inBlocked = InList(cmd, "b", blocked);
        cmd.CommandText = $"SELECT media_key, COUNT(*) FROM comments WHERE media_key IN {inKeys} AND user_id NOT IN {inBlocked} AND deleted_at IS NULL AND is_nsfw = 0 GROUP BY media_key";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result[r.GetString(0)] = (int)r.GetInt64(1);
        }

        return result;
    }
}
