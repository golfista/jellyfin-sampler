namespace Jellyfin.Plugin.CantvComments.Data;

/// <summary>
/// Movies a person has already seen (0.5.39, owner Dec 3 2026). Jellyfin clears Played when a rewatch starts and its
/// PlayCount counts starts, so it can't tell a half-done rewatch from a paused first watch. One row per (user, movie key),
/// source "seed" (already played or started when the feature arrived) or "finished" (Jellyfin marked it played). Only the
/// viewer's own banner and apps read it; rows go when the user is deleted or marks the movie unplayed.
/// </summary>
public sealed partial class Store
{
    public HashSet<string> SeenKeys(string userId)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT media_key FROM seen_movies WHERE user_id = $u";
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            set.Add(r.GetString(0));
        }

        return set;
    }

    public void MarkSeen(string userId, IEnumerable<string> keys, string source)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        foreach (var key in keys)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO seen_movies (user_id, media_key, seen_at, source) VALUES ($u, $k, $now, $s)";
            cmd.Parameters.AddWithValue("$u", userId);
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.Parameters.AddWithValue("$s", source);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public void Unsee(string userId, string key)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM seen_movies WHERE user_id = $u AND media_key = $k";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.ExecuteNonQuery();
    }

    public bool SeenSeeded(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM seen_seeded WHERE user_id = $u";
        cmd.Parameters.AddWithValue("$u", userId);
        return cmd.ExecuteScalar() is not null;
    }

    public void SetSeenSeeded(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO seen_seeded (user_id, seeded_at) VALUES ($u, $now)";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }
}

/// <summary>
/// 0.5.40: how far into each show a person has got (one row per show: the furthest episode finished and when). Jellyfin clears
/// an episode's Played when it starts again, so a rewatch could hide it. Same limits as seen_movies.
/// </summary>
public sealed partial class Store
{
    public Dictionary<string, (int S, int E, DateTime At)> SeenShows(string userId)
    {
        var map = new Dictionary<string, (int, int, DateTime)>(StringComparer.Ordinal);
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT media_key, season, episode, seen_at FROM seen_shows WHERE user_id = $u";
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var at = DateTime.TryParse(r.GetString(3), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;
            map[r.GetString(0)] = (r.GetInt32(1), r.GetInt32(2), at);
        }

        return map;
    }

    /// <summary>Moves the show's point forward only (force = set it exactly, after the person marked episodes unwatched).</summary>
    public void SetShowSeen(string userId, string key, int season, int episode, DateTime at, string source, bool force = false)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO seen_shows (user_id, media_key, season, episode, seen_at, source) VALUES ($u, $k, $s, $e, $at, $src) " +
            "ON CONFLICT(user_id, media_key) DO UPDATE SET season = excluded.season, episode = excluded.episode, seen_at = excluded.seen_at, source = excluded.source" +
            (force ? string.Empty : " WHERE excluded.season > seen_shows.season OR (excluded.season = seen_shows.season AND excluded.episode > seen_shows.episode)");
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$s", season);
        cmd.Parameters.AddWithValue("$e", episode);
        cmd.Parameters.AddWithValue("$at", at.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$src", source);
        cmd.ExecuteNonQuery();
    }

    public void DeleteShowSeen(string userId, string key)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM seen_shows WHERE user_id = $u AND media_key = $k";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.ExecuteNonQuery();
    }

    public void MarkShowsSeeded(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO seen_shows_seeded (user_id, seeded_at) VALUES ($u, $now)";
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.ExecuteNonQuery();
    }

    public bool ShowsSeeded(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM seen_shows_seeded WHERE user_id = $u";
        cmd.Parameters.AddWithValue("$u", userId);
        return cmd.ExecuteScalar() is not null;
    }
}
