using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.CantvComments.Data;

/// <summary>An admin promotion: a title recommended on Home to everyone, to groups or to chosen users.</summary>
public sealed record PromoRow(
    long Id,
    string MediaKey,
    string Label,
    string? Note,
    string Audience,
    long[] GroupIds,
    string[] UserIds,
    bool AnimeAware,
    string? StartsAt,
    string? EndsAt,
    int Priority,
    string CreatedBy,
    string CreatedAt,
    string UpdatedAt);

public sealed record GroupRow(long Id, string Name, string CreatedAt, string[] Members);

public sealed record LogRow(long Id, string At, string ActorId, string Action, string? Target, string? Detail);

/// <summary>SQL for the admin page (0.5.0): groups, promotions, user clean-up, log pruning.</summary>
public sealed partial class Store
{
    // ---------------- groups ----------------

    public List<GroupRow> Groups()
    {
        using var c = _db.Open();
        var members = new Dictionary<long, List<string>>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT group_id, user_id FROM user_group_members";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var g = r.GetInt64(0);
                if (!members.TryGetValue(g, out var l))
                {
                    members[g] = l = [];
                }

                l.Add(r.GetString(1));
            }
        }

        var list = new List<GroupRow>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, name, created_at FROM user_groups ORDER BY name COLLATE NOCASE";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                list.Add(new GroupRow(id, r.GetString(1), r.GetString(2), [.. members.GetValueOrDefault(id) ?? []]));
            }
        }

        return list;
    }

    /// <summary>Creates (id = null) or renames a group and replaces its members. Returns the id.</summary>
    public long SaveGroup(long? id, string name, IEnumerable<string> memberIds)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        long gid;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            if (id is null)
            {
                cmd.CommandText = "INSERT INTO user_groups (name, created_at) VALUES ($n, $now); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$now", Now());
            }
            else
            {
                cmd.CommandText = "UPDATE user_groups SET name = $n WHERE id = $id; SELECT $id;";
                cmd.Parameters.AddWithValue("$id", id.Value);
            }

            cmd.Parameters.AddWithValue("$n", name);
            gid = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM user_group_members WHERE group_id = $g";
            cmd.Parameters.AddWithValue("$g", gid);
            cmd.ExecuteNonQuery();
        }

        foreach (var u in memberIds.Distinct(StringComparer.Ordinal))
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO user_group_members (group_id, user_id) VALUES ($g, $u)";
            cmd.Parameters.AddWithValue("$g", gid);
            cmd.Parameters.AddWithValue("$u", u);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
        return gid;
    }

    public void DeleteGroup(long id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM user_group_members WHERE group_id = $id; DELETE FROM user_groups WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public HashSet<long> GroupsOf(string userId)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT group_id FROM user_group_members WHERE user_id = $u";
        cmd.Parameters.AddWithValue("$u", userId);
        var set = new HashSet<long>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            set.Add(r.GetInt64(0));
        }

        return set;
    }

    // ---------------- promotions ----------------

    private const string PromoCols = "id, media_key, label, note, audience, group_ids, user_ids, anime_aware, starts_at, ends_at, priority, created_by, created_at, updated_at";

    private static PromoRow ReadPromo(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.IsDBNull(3) ? null : r.GetString(3),
        r.GetString(4),
        [.. r.GetString(5).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => long.TryParse(s, CultureInfo.InvariantCulture, out var v) ? v : -1).Where(v => v > 0)],
        r.GetString(6).Split(',', StringSplitOptions.RemoveEmptyEntries),
        r.GetInt64(7) != 0,
        r.IsDBNull(8) ? null : r.GetString(8),
        r.IsDBNull(9) ? null : r.GetString(9),
        (int)r.GetInt64(10),
        r.GetString(11),
        r.GetString(12),
        r.GetString(13));

    /// <summary>All promotions (activeOnly: started and not ended), highest priority first, then newest.</summary>
    public List<PromoRow> Promos(bool activeOnly)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {PromoCols} FROM promos"
            + (activeOnly ? " WHERE (starts_at IS NULL OR starts_at <= $now) AND (ends_at IS NULL OR ends_at > $now)" : string.Empty)
            + " ORDER BY priority DESC, created_at DESC";
        cmd.Parameters.AddWithValue("$now", Now());
        var list = new List<PromoRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadPromo(r));
        }

        return list;
    }

    public PromoRow? GetPromo(long id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {PromoCols} FROM promos WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadPromo(r) : null;
    }

    /// <summary>Creates (p.Id = 0) or updates a promotion. Returns the id.</summary>
    public long SavePromo(PromoRow p)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        if (p.Id == 0)
        {
            cmd.CommandText = """
                INSERT INTO promos (media_key, label, note, audience, group_ids, user_ids, anime_aware, starts_at, ends_at, priority, created_by, created_at, updated_at)
                VALUES ($k, $l, $n, $a, $g, $u, $an, $s, $e, $p, $by, $now, $now); SELECT last_insert_rowid();
                """;
        }
        else
        {
            cmd.CommandText = """
                UPDATE promos SET media_key = $k, label = $l, note = $n, audience = $a, group_ids = $g, user_ids = $u, anime_aware = $an,
                  starts_at = $s, ends_at = $e, priority = $p, updated_at = $now WHERE id = $id; SELECT $id;
                """;
            cmd.Parameters.AddWithValue("$id", p.Id);
        }

        cmd.Parameters.AddWithValue("$k", p.MediaKey);
        cmd.Parameters.AddWithValue("$l", p.Label);
        cmd.Parameters.AddWithValue("$n", (object?)p.Note ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$a", p.Audience);
        cmd.Parameters.AddWithValue("$g", string.Join(',', p.GroupIds));
        cmd.Parameters.AddWithValue("$u", string.Join(',', p.UserIds));
        cmd.Parameters.AddWithValue("$an", p.AnimeAware ? 1 : 0);
        cmd.Parameters.AddWithValue("$s", (object?)p.StartsAt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$e", (object?)p.EndsAt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$p", p.Priority);
        cmd.Parameters.AddWithValue("$by", p.CreatedBy);
        cmd.Parameters.AddWithValue("$now", Now());
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void DeletePromo(long id)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM promos WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    // ---------------- admin log ----------------

    public List<LogRow> LogEntries(string? targetPrefix, int limit)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, at, actor_id, action, target, detail FROM moderation_log"
            + (targetPrefix is null ? string.Empty : " WHERE target LIKE $t ESCAPE '\\'")
            + " ORDER BY at DESC LIMIT $lim";
        if (targetPrefix is not null)
        {
            cmd.Parameters.AddWithValue("$t", targetPrefix.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%");
        }

        cmd.Parameters.AddWithValue("$lim", limit);
        var list = new List<LogRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LogRow(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
        }

        return list;
    }

    /// <summary>Admin/moderation log entries older than the cut-off are deleted (privacy policy: kept 1 year).</summary>
    public int PruneLog(DateTime olderThanUtc)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM moderation_log WHERE at < $cut";
        cmd.Parameters.AddWithValue("$cut", olderThanUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture));
        return cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// A Jellyfin user was deleted: their ratings, "Not interested" list, taste stamp, prefs, spoiler reveals, group
    /// memberships, promotions aimed at them and the admin log entries about them go too. Their comments, reactions and
    /// votes stay part of other people's threads.
    /// </summary>
    public void DeleteUserData(string userId)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        foreach (var sql in new[]
        {
            "DELETE FROM ratings WHERE user_id = $u",
            "DELETE FROM dismissals WHERE user_id = $u",
            "DELETE FROM taste_changes WHERE user_id = $u",
            "DELETE FROM user_prefs WHERE user_id = $u",
            "DELETE FROM comment_reveals WHERE user_id = $u",
            "DELETE FROM user_group_members WHERE user_id = $u",
            "DELETE FROM user_blocks WHERE blocker_id = $u OR blocked_id = $u",
            "DELETE FROM seen_movies WHERE user_id = $u",
            "DELETE FROM seen_seeded WHERE user_id = $u",
            "DELETE FROM seen_shows WHERE user_id = $u",
            "DELETE FROM seen_shows_seeded WHERE user_id = $u",
            "DELETE FROM moderation_log WHERE target LIKE $t ESCAPE '\\'",
        })
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$u", userId);
            cmd.Parameters.AddWithValue("$t", "user:" + userId + "%");
            cmd.ExecuteNonQuery();
        }

        // Take them out of promotions aimed at chosen users.
        var promos = new List<(long Id, string Users)>();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, user_ids FROM promos WHERE user_ids LIKE $l";
            cmd.Parameters.AddWithValue("$l", "%" + userId + "%");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                promos.Add((r.GetInt64(0), r.GetString(1)));
            }
        }

        foreach (var (id, users) in promos)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE promos SET user_ids = $v WHERE id = $id";
            cmd.Parameters.AddWithValue("$v", string.Join(',', users.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(x => !string.Equals(x, userId, StringComparison.Ordinal))));
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>Counts per user for the admin Taste list: (ratings, notInterested).</summary>
    public Dictionary<string, (int Ratings, int NotInterested)> TasteCounts()
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT user_id, SUM(r), SUM(d) FROM (
              SELECT user_id, 1 AS r, 0 AS d FROM ratings
              UNION ALL SELECT user_id, 0, 1 FROM dismissals) GROUP BY user_id
            """;
        var map = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[r.GetString(0)] = ((int)r.GetInt64(1), (int)r.GetInt64(2));
        }

        return map;
    }
}
