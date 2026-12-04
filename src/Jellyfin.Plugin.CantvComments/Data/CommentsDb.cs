using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CantvComments.Data;

/// <summary>
/// Plain ADO.NET over the host's Microsoft.Data.Sqlite (no EF Core, so no EF version to track).
/// One file: {DataPath}/cantv-comments/comments.db, WAL mode, hand-rolled versioned migrations.
/// </summary>
public sealed class CommentsDb
{
    private static readonly string[] Migrations =
    [
        // v1
        """
        CREATE TABLE comments (
          id              INTEGER PRIMARY KEY AUTOINCREMENT,
          media_key       TEXT NOT NULL,
          episode_key     TEXT,
          user_id         TEXT NOT NULL,
          parent_id       INTEGER REFERENCES comments(id),
          body            TEXT NOT NULL,
          timestamp_ticks INTEGER,
          is_spoiler      INTEGER NOT NULL DEFAULT 0,
          is_nsfw         INTEGER NOT NULL DEFAULT 0,
          created_at      TEXT NOT NULL,
          edited_at       TEXT,
          edit_count      INTEGER NOT NULL DEFAULT 0,
          deleted_at      TEXT,
          deleted_by      TEXT,
          is_fallback_key INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_comments_media   ON comments(media_key, created_at);
        CREATE INDEX ix_comments_episode ON comments(episode_key);
        CREATE INDEX ix_comments_user    ON comments(user_id, created_at);
        CREATE INDEX ix_comments_parent  ON comments(parent_id);

        -- Previous versions of a comment (the live version stays in comments). version 1 = original text.
        CREATE TABLE comment_edits (
          comment_id INTEGER NOT NULL REFERENCES comments(id),
          version    INTEGER NOT NULL,
          body       TEXT NOT NULL,
          is_spoiler INTEGER NOT NULL,
          is_nsfw    INTEGER NOT NULL,
          created_at TEXT NOT NULL,
          PRIMARY KEY (comment_id, version)
        );

        CREATE TABLE reactions (
          comment_id INTEGER NOT NULL REFERENCES comments(id),
          user_id    TEXT NOT NULL,
          emoji      TEXT NOT NULL,
          created_at TEXT NOT NULL,
          PRIMARY KEY (comment_id, user_id)
        );

        CREATE TABLE comment_reveals (
          comment_id  INTEGER NOT NULL REFERENCES comments(id),
          user_id     TEXT NOT NULL,
          revealed_at TEXT NOT NULL,
          PRIMARY KEY (comment_id, user_id)
        );

        CREATE TABLE ratings (
          media_key  TEXT NOT NULL,
          user_id    TEXT NOT NULL,
          value      INTEGER NOT NULL CHECK (value BETWEEN 1 AND 5),
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL,
          PRIMARY KEY (media_key, user_id)
        );
        CREATE INDEX ix_ratings_user ON ratings(user_id, updated_at);

        CREATE TABLE reports (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          comment_id  INTEGER NOT NULL REFERENCES comments(id),
          reporter_id TEXT NOT NULL,
          reason      TEXT NOT NULL,
          detail      TEXT,
          created_at  TEXT NOT NULL,
          resolved_at TEXT,
          resolved_by TEXT,
          resolution  TEXT
        );

        CREATE TABLE user_bans (
          user_id    TEXT PRIMARY KEY,
          banned_at  TEXT NOT NULL,
          banned_by  TEXT NOT NULL,
          reason     TEXT,
          expires_at TEXT
        );

        CREATE TABLE user_prefs (
          user_id             TEXT PRIMARY KEY,
          nsfw_mode           TEXT NOT NULL DEFAULT 'blur',
          embed_images        INTEGER,
          embed_admin_allow   INTEGER NOT NULL DEFAULT 0,
          below_seekbar       INTEGER NOT NULL DEFAULT 0,
          profile_private     INTEGER NOT NULL DEFAULT 0,
          hide_history        INTEGER NOT NULL DEFAULT 0,
          hide_now_watching   INTEGER NOT NULL DEFAULT 0,
          hide_bingeing       INTEGER NOT NULL DEFAULT 0,
          hide_stats          INTEGER NOT NULL DEFAULT 0,
          hide_ratings        INTEGER NOT NULL DEFAULT 0,
          hide_taste          INTEGER NOT NULL DEFAULT 0,
          hide_comments       INTEGER NOT NULL DEFAULT 0,
          hide_favorites      INTEGER NOT NULL DEFAULT 0,
          hide_syncplay       INTEGER NOT NULL DEFAULT 0,
          block_invites       INTEGER NOT NULL DEFAULT 0,
          updated_at          TEXT NOT NULL
        );

        CREATE TABLE moderation_log (
          id       INTEGER PRIMARY KEY AUTOINCREMENT,
          at       TEXT NOT NULL,
          actor_id TEXT NOT NULL,
          action   TEXT NOT NULL,
          target   TEXT,
          detail   TEXT
        );
        """,

        // v2: OMDb answers fetched with the owner's own key (only when Jellyfin's cache has no file for the title)
        """
        CREATE TABLE external_ratings (
          imdb_id    TEXT PRIMARY KEY,
          json       TEXT NOT NULL,
          fetched_at TEXT NOT NULL
        );
        """,

        // v3: pinned comments (admin)
        """
        ALTER TABLE comments ADD COLUMN pinned_at TEXT;
        ALTER TABLE comments ADD COLUMN pinned_by TEXT;
        """,

        // v4: likes / dislikes (one vote per user per comment, counts are public)
        """
        CREATE TABLE comment_votes (
          comment_id INTEGER NOT NULL REFERENCES comments(id),
          user_id    TEXT NOT NULL,
          value      INTEGER NOT NULL CHECK (value IN (-1, 1)),
          created_at TEXT NOT NULL,
          PRIMARY KEY (comment_id, user_id)
        );
        """,

        // v5: per-user switch to turn seek-bar comments off entirely
        """
        ALTER TABLE user_prefs ADD COLUMN hide_seekbar INTEGER NOT NULL DEFAULT 0;
        """,

        // v6: per comment, whether the author's star rating shows next to their name (default yes)
        """
        ALTER TABLE comments ADD COLUMN show_rating INTEGER NOT NULL DEFAULT 1;
        """,

        // v7: ratings become four tiers, 1 Ass · 2 Bad · 3 I like it · 4 I love it (old 1–5 stars: 1→1, 2→2, 3/4→3, 5→4);
        // a per-user "Not interested" list; and a per-user "taste changed at" stamp so Discover can recompute right away.
        """
        UPDATE ratings SET value = CASE value WHEN 4 THEN 3 WHEN 5 THEN 4 ELSE value END;
        CREATE TABLE dismissals (
          media_key  TEXT NOT NULL,
          user_id    TEXT NOT NULL,
          created_at TEXT NOT NULL,
          PRIMARY KEY (media_key, user_id)
        );
        CREATE INDEX ix_dismissals_user ON dismissals(user_id, created_at);
        CREATE TABLE taste_changes (
          user_id    TEXT PRIMARY KEY,
          changed_at TEXT NOT NULL
        );
        """,

        // v8 (0.5.0): admin page. Named user groups, admin promotions ("Recommended by admins" on Home), log pruning index.
        """
        CREATE TABLE user_groups (
          id         INTEGER PRIMARY KEY AUTOINCREMENT,
          name       TEXT NOT NULL UNIQUE,
          created_at TEXT NOT NULL
        );
        CREATE TABLE user_group_members (
          group_id INTEGER NOT NULL REFERENCES user_groups(id) ON DELETE CASCADE,
          user_id  TEXT NOT NULL,
          PRIMARY KEY (group_id, user_id)
        );
        CREATE TABLE promos (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          media_key   TEXT NOT NULL,
          label       TEXT NOT NULL DEFAULT 'auto',
          note        TEXT,
          audience    TEXT NOT NULL DEFAULT 'all',
          group_ids   TEXT NOT NULL DEFAULT '',
          user_ids    TEXT NOT NULL DEFAULT '',
          anime_aware INTEGER NOT NULL DEFAULT 1,
          starts_at   TEXT,
          ends_at     TEXT,
          priority    INTEGER NOT NULL DEFAULT 0,
          created_by  TEXT NOT NULL,
          created_at  TEXT NOT NULL,
          updated_at  TEXT NOT NULL
        );
        CREATE INDEX ix_modlog_at ON moderation_log(at);
        """,

        // v9 (0.5.31): per-viewer blocks (App Store guideline 1.2). The blocker never sees the blocked person's comments;
        // nobody else is affected and the blocked person is never told.
        """
        CREATE TABLE user_blocks (
          blocker_id TEXT NOT NULL,
          blocked_id TEXT NOT NULL,
          created_at TEXT NOT NULL,
          PRIMARY KEY (blocker_id, blocked_id)
        );
        CREATE INDEX ix_blocks_blocked ON user_blocks(blocked_id);
        """,

        // v10 (0.5.39): movies each person has already seen (SeenStore). Only their own banner and apps read it.
        """
        CREATE TABLE seen_movies (
          user_id   TEXT NOT NULL,
          media_key TEXT NOT NULL,
          seen_at   TEXT NOT NULL,
          source    TEXT NOT NULL,
          PRIMARY KEY (user_id, media_key)
        );
        CREATE TABLE seen_seeded (
          user_id   TEXT PRIMARY KEY,
          seeded_at TEXT NOT NULL
        );
        """,

        // v11 (0.5.40): how far into each show a person has got (one row per show; SeenStore). Only their own banner reads it.
        """
        CREATE TABLE seen_shows (
          user_id   TEXT NOT NULL,
          media_key TEXT NOT NULL,
          season    INTEGER NOT NULL,
          episode   INTEGER NOT NULL,
          seen_at   TEXT NOT NULL,
          source    TEXT NOT NULL,
          PRIMARY KEY (user_id, media_key)
        );
        CREATE TABLE seen_shows_seeded (
          user_id   TEXT PRIMARY KEY,
          seeded_at TEXT NOT NULL
        );
        """,
    ];

    private readonly string _connectionString;
    private readonly ILogger<CommentsDb> _logger;
    private readonly object _initLock = new();
    private bool _initialized;

    public CommentsDb(ILogger<CommentsDb> logger)
    {
        _logger = logger;
        var folder = Plugin.Instance?.DataFolder ?? throw new InvalidOperationException("plugin not initialised");
        FilePath = Path.Combine(folder, "comments.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 15,
            Pooling = true,
        }.ToString();
    }

    public string FilePath { get; }

    public SqliteConnection Open()
    {
        EnsureInitialized();
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 15000;";
        cmd.ExecuteNonQuery();
        return c;
    }

    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized)
            {
                return;
            }

            using var c = new SqliteConnection(_connectionString);
            c.Open();
            Exec(c, "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");
            Exec(c, "CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);");
            long current;
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version";
                current = (long)cmd.ExecuteScalar()!;
            }

            for (var v = (int)current; v < Migrations.Length; v++)
            {
                using var tx = c.BeginTransaction();
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = Migrations[v];
                    cmd.ExecuteNonQuery();
                }

                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO schema_version (version) VALUES ($v)";
                    cmd.Parameters.AddWithValue("$v", v + 1);
                    cmd.ExecuteNonQuery();
                }

                tx.Commit();
                _logger.LogInformation("[cantv-comments] database migrated to v{Version}", v + 1);
            }

            _initialized = true;
        }
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Weekly safety copy (VACUUM INTO), keeps the newest 4 (privacy policy: deleted data leaves backups within 30 days).</summary>
    public void Backup()
    {
        var dir = Path.Combine(Path.GetDirectoryName(FilePath)!, "backups");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, $"comments-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");
        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "VACUUM INTO $p";
            cmd.Parameters.AddWithValue("$p", target);
            cmd.ExecuteNonQuery();
        }

        foreach (var old in new DirectoryInfo(dir).GetFiles("comments-*.db").OrderByDescending(f => f.Name).Skip(4))
        {
            old.Delete();
        }
    }
}
