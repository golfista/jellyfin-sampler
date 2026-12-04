using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Jellyfin.Plugin.CantvComments.Api;
using Jellyfin.Plugin.CantvComments.Data;
using Jellyfin.Plugin.CantvComments.Keys;

namespace Jellyfin.Plugin.CantvComments.Services;

public sealed class ApiException : Exception
{
    public ApiException(int status, string code, string message)
        : base(message)
    {
        Status = status;
        Code = code;
    }

    public int Status { get; }

    public string Code { get; }
}

/// <summary>Business rules: spoiler/NSFW gating, permissions, validation, rate limits, DTO building.</summary>
public sealed class CommentService
{
    public static readonly string[] ReactionSet = ["👍", "❤️", "😂", "😮", "😢", "🔥"];

    private static readonly string[] ReportReasons = ["spam", "harassment", "spoiler_not_marked", "should_be_nsfw", "inappropriate", "other"];

    private readonly Store _store;
    private readonly KeyIndex _index;
    private readonly WatchStateService _watch;
    private readonly ViewerFactory _viewers;
    private readonly ConcurrentDictionary<string, Queue<DateTime>> _rate = new();

    public CommentService(Store store, KeyIndex index, WatchStateService watch, ViewerFactory viewers)
    {
        _store = store;
        _index = index;
        _watch = watch;
        _viewers = viewers;
    }

    // ------------------------------------------------------------------ keys

    public static CantvKey ParseKey(string? raw, string what = "key")
    {
        if (!CantvKey.TryParse(raw, out var k))
        {
            throw new ApiException(400, "validation", $"invalid {what}");
        }

        return k;
    }

    public CantvKey ParseThreadKey(string? raw)
    {
        var k = ParseKey(raw, "mediaKey");
        if (k.Kind is not (KeyKind.Movie or KeyKind.Series))
        {
            throw new ApiException(400, "validation", "mediaKey must be a movie or series key");
        }

        if (!_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "no such title in this library");
        }

        return k;
    }

    private CantvKey? ParseEpisodeKey(CantvKey thread, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var ek = ParseKey(raw, "episodeKey");
        if (thread.Kind != KeyKind.Series || ek.Kind != KeyKind.Episode || ek.ThreadKey != thread)
        {
            throw new ApiException(400, "validation", "episodeKey must be an episode of this series");
        }

        return ek;
    }

    // ------------------------------------------------------------------ read

    public ThreadDto GetThread(Viewer viewer, string mediaKey, string? episode, string? sort, string? cursor, int? limit, long? positionTicks)
    {
        var thread = ParseThreadKey(mediaKey);
        var ek = ParseEpisodeKey(thread, episode);
        sort = sort is "oldest" or "timestamp" or "newest" ? sort : "top";
        var lim = Math.Clamp(limit ?? 50, 1, sort == "timestamp" ? 1000 : 100);
        var offset = 0;
        if (sort == "top" && !string.IsNullOrEmpty(cursor) && !int.TryParse(cursor.StartsWith("o:", StringComparison.Ordinal) ? cursor[2..] : "x", NumberStyles.Integer, CultureInfo.InvariantCulture, out offset))
        {
            throw new ApiException(400, "validation", "bad cursor");
        }

        var rows = sort == "top"
            ? _store.ListTop(thread.ToString(), ek?.ToString(), offset, lim + 1)
            : _store.ListTopLevel(thread.ToString(), ek?.ToString(), sort, DecodeCursor(cursor), lim + 1);
        var hasMore = sort != "timestamp" && rows.Count > lim;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        if (cursor is null && sort != "timestamp")
        {
            rows.InsertRange(0, _store.ListPinned(thread.ToString(), ek?.ToString()));
        }

        var replies = _store.ListReplies(rows.Select(r => r.Id).ToList());
        var positionHint = positionTicks is > 0 ? (Key: ek?.ToString() ?? (thread.Kind == KeyKind.Movie ? thread.ToString() : null), Ticks: positionTicks.Value) : default;

        var dtos = Build(viewer, thread, rows, replies, positionHint);
        return new ThreadDto
        {
            Items = dtos,
            NextCursor = !hasMore || rows.Count == 0 ? null : sort == "top" ? "o:" + (offset + lim).ToString(CultureInfo.InvariantCulture) : EncodeCursor(rows[^1]),
            ItemIds = ItemIdsFor(thread, rows.Select(r => r.EpisodeKey).Append(ek?.ToString())),
        };
    }

    private Dictionary<string, string> ItemIdsFor(CantvKey thread, IEnumerable<string?> episodeKeys)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (thread.Kind == KeyKind.Movie)
        {
            var movie = _index.ResolveThread(thread).FirstOrDefault();
            if (movie is not null)
            {
                map[thread.ToString()] = movie.Id.ToString("N");
            }

            return map;
        }

        var wanted = episodeKeys.Where(k => k is not null).Cast<string>().ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0)
        {
            return map;
        }

        foreach (var (key, id) in _index.EpisodesOf(thread))
        {
            if (wanted.Contains(key) && !map.ContainsKey(key))
            {
                map[key] = id.ToString("N");
            }
        }

        return map;
    }

    /// <summary>Episode list of a series thread, for the composer's episode picker: key, season, episode, name, item id.</summary>
    public List<object> Episodes(string mediaKey)
    {
        var thread = ParseThreadKey(mediaKey);
        if (thread.Kind != KeyKind.Series)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<(int S, int E, object O)>();
        foreach (var (key, id) in _index.EpisodesOf(thread))
        {
            if (!seen.Add(key) || !CantvKey.TryParse(key, out var k))
            {
                continue;
            }

            var item = _index.GetItem(id);
            list.Add((k.Season!.Value, k.Episode!.Value, new { key, season = k.Season, episode = k.Episode, name = item?.Name, itemId = id.ToString("N") }));
        }

        return list.OrderBy(x => x.S == 0 ? int.MaxValue : x.S).ThenBy(x => x.E).Select(x => x.O).ToList();
    }

    public CommentDto GetOne(Viewer viewer, long id)
    {
        var row = _store.GetComment(id) ?? throw new ApiException(404, "not_found", "no such comment");
        if (!CantvKey.TryParse(row.MediaKey, out var thread))
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        if (row.ParentId is not null)
        {
            var root = RootOf(row);
            var all = Build(viewer, thread, [root], _store.ListReplies([root.Id]), default);
            return all.FirstOrDefault()?.Replies?.FirstOrDefault(r => r.Id == id) ?? throw new ApiException(404, "not_found", "no such comment");
        }

        var dto = Build(viewer, thread, [row], _store.ListReplies([row.Id]), default).FirstOrDefault();
        return dto ?? throw new ApiException(404, "not_found", "no such comment");
    }

    private enum Gate
    {
        Visible,
        Excluded,
        NotWatched,
        FutureTimestamp,
        Nsfw,
        ManualSpoiler,
    }

    private static string? ReasonOf(Gate g) => g switch
    {
        Gate.NotWatched => "not_watched",
        Gate.FutureTimestamp => "future_timestamp",
        Gate.Nsfw => "nsfw",
        Gate.ManualSpoiler => "manual_spoiler",
        _ => null,
    };

    /// <summary>
    /// Spoiler rules (plan §2): a comment tagged to an episode/movie is blurred if the viewer hasn't started it,
    /// or is part-way through and the comment's timestamp is past their position. Played = visible (rewatchers see all).
    /// NSFW: hide → excluded; blur → blurred unless revealed. Manual spoiler → blurred unless revealed.
    /// The author always sees their own comment. A reveal lifts every blur for that comment (not NSFW exclusion).
    /// </summary>
    private static Gate Evaluate(Viewer v, CommentRow c, string threadKey, string? targetKey, long? timestamp, IReadOnlyDictionary<string, WatchInfo> watch, (string? Key, long Ticks) hint, bool revealed)
    {
        if (c.IsNsfw && v.NsfwMode == "hide" && c.UserId != v.Id)
        {
            return Gate.Excluded;
        }

        if (c.UserId != v.Id && v.Blocked.Value.Contains(c.UserId))
        {
            return Gate.Excluded;   // someone this viewer blocked: gone with everything under it, for this viewer only
        }

        if (c.UserId == v.Id || revealed)
        {
            return Gate.Visible;
        }

        if (targetKey is not null)
        {
            var w = watch.TryGetValue(targetKey, out var wi) ? wi : default;
            var pos = w.PositionTicks;
            if (hint.Key == targetKey && hint.Ticks > pos)
            {
                pos = hint.Ticks;
            }

            if (!w.Played)
            {
                if (pos <= 0)
                {
                    return Gate.NotWatched;
                }

                if (timestamp is not null && timestamp.Value > pos)
                {
                    return Gate.FutureTimestamp;
                }
            }
        }

        if (c.IsNsfw && v.NsfwMode != "show")
        {
            return Gate.Nsfw;
        }

        // Marked spoiler: blurred until clicked, unless the viewer has already watched what it's about
        // (the episode/movie; for a whole-show comment, the whole show).
        if (c.IsSpoiler)
        {
            var played = watch.TryGetValue(targetKey ?? threadKey, out var pw) && pw.Played;
            return played ? Gate.Visible : Gate.ManualSpoiler;
        }

        return Gate.Visible;
    }

    private List<CommentDto> Build(Viewer viewer, CantvKey thread, List<CommentRow> top, List<CommentRow> replies, (string? Key, long Ticks) hint)
    {
        var all = top.Concat(replies).ToList();
        var ids = all.Select(r => r.Id).ToList();

        // Watch state only for the keys these comments point at.
        var targetKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in top)
        {
            var t = TargetOf(thread, r);
            if (t is not null)
            {
                targetKeys.Add(t);
            }
        }

        var watch = _watch.For(viewer.User, thread, targetKeys);
        if (thread.Kind == KeyKind.Series && top.Concat(replies).Any(r => r.IsSpoiler && r.EpisodeKey is null))
        {
            watch[thread.ToString()] = new WatchInfo(_watch.SeriesPlayed(viewer.User, thread), 0);
        }
        var revealed = _store.Revealed(ids, viewer.Id);
        var (reactCounts, myReactions) = _store.Reactions(ids, viewer.Id);
        var (voteCounts, myVotes) = _store.Votes(ids, viewer.Id);
        var ratings = AuthorRatings(thread, all);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        string Name(string uid)
        {
            if (!names.TryGetValue(uid, out var n))
            {
                names[uid] = n = _viewers.NameOf(uid);
            }

            return n;
        }

        // Group every reply (any depth) under its top-level comment.
        var topIds = top.Select(t => t.Id).ToHashSet();
        var parentOf = replies.ToDictionary(r => r.Id, r => r.ParentId!.Value);
        long RootId(long id)
        {
            var cur = id;
            for (var guard = 0; guard < 100 && !topIds.Contains(cur) && parentOf.TryGetValue(cur, out var p); guard++)
            {
                cur = p;
            }

            return cur;
        }

        var repliesByRoot = replies.GroupBy(r => RootId(r.Id)).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<CommentDto>();
        foreach (var c in top)
        {
            var target = TargetOf(thread, c);
            var gate = c.DeletedAt is not null ? Gate.Visible : Evaluate(viewer, c, thread.ToString(), target, c.TimestampTicks, watch, hint, revealed.Contains(c.Id));
            if (gate == Gate.Excluded)
            {
                continue;
            }

            var dto = ToDto(viewer, c, gate, Name, ratings, reactCounts, myReactions, voteCounts, myVotes);
            var kids = repliesByRoot.GetValueOrDefault(c.Id) ?? [];
            var watchGated = gate is Gate.NotWatched or Gate.FutureTimestamp;
            if (watchGated)
            {
                var live = kids.Count(k => k.DeletedAt is null && !(k.IsNsfw && viewer.NsfwMode == "hide") && !viewer.Blocked.Value.Contains(k.UserId));
                dto.RepliesHidden = live > 0;
                dto.ReplyCount = live;
                dto.Replies = [];
            }
            else
            {
                // Walk the tree in order. An excluded reply (hidden NSFW) takes its whole subtree with it;
                // a deleted one stays as "[deleted]" only if something visible hangs under it.
                var children = kids.GroupBy(k => k.ParentId!.Value).ToDictionary(g => g.Key, g => g.ToList());
                var outList = new List<CommentDto>();
                bool Walk(long parentId, long? inheritedTs)
                {
                    var any = false;
                    foreach (var k in children.GetValueOrDefault(parentId) ?? [])
                    {
                        if (k.DeletedAt is not null)
                        {
                            var at = outList.Count;
                            var placeholder = ToDto(viewer, k, Gate.Visible, Name, ratings, reactCounts, myReactions, voteCounts, myVotes);
                            outList.Add(placeholder);
                            if (!Walk(k.Id, inheritedTs))
                            {
                                outList.RemoveAt(at);
                            }
                            else
                            {
                                any = true;
                            }

                            continue;
                        }

                        var kg = Evaluate(viewer, k, thread.ToString(), target, k.TimestampTicks ?? inheritedTs, watch, hint, revealed.Contains(k.Id));
                        if (kg == Gate.Excluded)
                        {
                            continue;
                        }

                        outList.Add(ToDto(viewer, k, kg, Name, ratings, reactCounts, myReactions, voteCounts, myVotes));
                        any = true;
                        Walk(k.Id, k.TimestampTicks ?? inheritedTs);
                    }

                    return any;
                }

                Walk(c.Id, c.TimestampTicks);
                dto.Replies = outList;
                dto.ReplyCount = outList.Count(r => !r.Deleted);
            }

            result.Add(dto);
        }

        return result;
    }

    private CommentRow RootOf(CommentRow row)
    {
        var cur = row;
        for (var guard = 0; guard < 100 && cur.ParentId is not null; guard++)
        {
            cur = _store.GetComment(cur.ParentId.Value) ?? cur;
            if (cur.ParentId is null)
            {
                break;
            }
        }

        return cur;
    }

    private static string? TargetOf(CantvKey thread, CommentRow c)
        => c.EpisodeKey ?? (thread.Kind == KeyKind.Movie ? thread.ToString() : null);

    private CommentDto ToDto(Viewer viewer, CommentRow c, Gate gate, Func<string, string> name, Dictionary<string, int> ratings,
        Dictionary<long, Dictionary<string, int>> reactCounts, Dictionary<long, string> mine,
        Dictionary<long, (int Up, int Down)> votes, Dictionary<long, int> myVotes)
    {
        var (up, down) = votes.GetValueOrDefault(c.Id);
        var deleted = c.DeletedAt is not null;
        var blurred = !deleted && gate != Gate.Visible;
        var isMine = c.UserId == viewer.Id;
        return new CommentDto
        {
            Id = c.Id,
            MediaKey = c.MediaKey,
            EpisodeKey = c.EpisodeKey,
            ParentId = c.ParentId,
            UserId = deleted ? string.Empty : c.UserId,
            Username = deleted ? string.Empty : name(c.UserId),
            AuthorRating = deleted || !c.ShowRating ? null : RatingFor(c, ratings),
            ShowRating = c.ShowRating,
            Body = deleted || blurred ? null : c.Body,
            TimestampTicks = deleted ? null : c.TimestampTicks,
            IsSpoiler = c.IsSpoiler,
            IsNsfw = c.IsNsfw,
            CreatedAt = c.CreatedAt,
            EditedAt = deleted ? null : c.EditedAt,
            EditCount = deleted ? 0 : c.EditCount,
            Deleted = deleted,
            Reactions = deleted ? [] : reactCounts.GetValueOrDefault(c.Id) ?? [],
            MyReaction = mine.GetValueOrDefault(c.Id),
            Likes = deleted ? 0 : up,
            Dislikes = deleted ? 0 : down,
            MyVote = myVotes.GetValueOrDefault(c.Id),
            Blurred = blurred,
            BlurReason = blurred ? ReasonOf(gate) : null,
            IsPinned = c.PinnedAt is not null && !deleted,
            IsMine = isMine,
            CanEdit = !deleted && viewer.CanWrite && (isMine || viewer.IsAdmin),
            CanDelete = !deleted && (isMine || viewer.IsAdmin),
        };
    }

    /// <summary>Author's rating shown by their name: episode → season → series; movie → movie.</summary>
    private Dictionary<string, int> AuthorRatings(CantvKey thread, List<CommentRow> rows)
    {
        var users = rows.Where(r => r.DeletedAt is null).Select(r => r.UserId).Distinct().ToList();
        var keys = new HashSet<string>(StringComparer.Ordinal) { thread.ToString() };
        foreach (var r in rows)
        {
            if (r.EpisodeKey is not null && CantvKey.TryParse(r.EpisodeKey, out var ek))
            {
                keys.Add(ek.ToString());
                keys.Add(ek.SeasonKey!.ToString());
            }
        }

        return _store.RatingsFor(users, keys);
    }

    private static int? RatingFor(CommentRow c, Dictionary<string, int> ratings)
    {
        if (c.EpisodeKey is not null && CantvKey.TryParse(c.EpisodeKey, out var ek))
        {
            if (ratings.TryGetValue(c.UserId + "|" + ek, out var e))
            {
                return e;
            }

            if (ratings.TryGetValue(c.UserId + "|" + ek.SeasonKey, out var s))
            {
                return s;
            }
        }

        return ratings.TryGetValue(c.UserId + "|" + c.MediaKey, out var t) ? t : null;
    }

    // ------------------------------------------------------------------ write

    private static void RequireWrite(Viewer v)
    {
        if (v.Ban is not null)
        {
            throw new ApiException(403, "banned", v.Ban.Reason ?? "you can't post right now");
        }

        if (v.IsReadOnly)
        {
            throw new ApiException(403, "read_only", "this account can read comments but not post");
        }
    }

    private string CleanBody(string? body)
    {
        var b = (body ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        var max = Plugin.Instance!.Configuration.MaxBodyLength;
        if (b.Length == 0)
        {
            throw new ApiException(400, "validation", "comment is empty");
        }

        if (new StringInfo(b).LengthInTextElements > max)
        {
            throw new ApiException(400, "validation", $"comment is longer than {max} characters");
        }

        return b;
    }

    private static long? CleanTimestamp(long? ticks)
    {
        if (ticks is null)
        {
            return null;
        }

        if (ticks < 0 || ticks > TimeSpan.FromHours(24).Ticks)
        {
            throw new ApiException(400, "validation", "timestamp out of range");
        }

        return ticks;
    }

    private void RateLimit(Viewer v, string bucket, int max, TimeSpan window)
    {
        var q = _rate.GetOrAdd(v.Id + ":" + bucket, _ => new Queue<DateTime>());
        lock (q)
        {
            var now = DateTime.UtcNow;
            while (q.Count > 0 && now - q.Peek() > window)
            {
                q.Dequeue();
            }

            if (q.Count >= max && !v.IsAdmin)
            {
                var retry = (int)Math.Ceiling((window - (now - q.Peek())).TotalSeconds);
                throw new ApiException(429, "rate_limited", $"slow down, try again in {Math.Max(retry, 1)} s");
            }

            q.Enqueue(now);
        }
    }

    public CommentDto Post(Viewer viewer, string mediaKey, PostCommentRequest req)
    {
        RequireWrite(viewer);
        var thread = ParseThreadKey(mediaKey);
        var body = CleanBody(req.Body);
        var ts = CleanTimestamp(req.TimestampTicks);
        if (req.IsNsfw && viewer.IsRestricted)
        {
            throw new ApiException(403, "restricted", "this account can't post NSFW comments");
        }

        CantvKey? ek;
        long? parentId = null;
        if (req.ParentId is not null)
        {
            var parent = _store.GetComment(req.ParentId.Value);
            if (parent is null || parent.DeletedAt is not null || parent.MediaKey != thread.ToString())
            {
                throw new ApiException(400, "validation", "parent comment not found in this thread");
            }

            // Replies to replies are allowed; every reply carries its top-level comment's episode.
            parentId = parent.Id;
            var root = RootOf(parent);
            ek = root.EpisodeKey is null ? null : ParseKey(root.EpisodeKey);
        }
        else
        {
            ek = ParseEpisodeKey(thread, req.EpisodeKey);
            if (ek is not null && !_index.EpisodesOf(thread).Any(e => e.Key == ek.ToString()))
            {
                throw new ApiException(400, "validation", "that episode isn't in this library");
            }
        }

        // No explicit timestamp: the first time typed in the text ("1:21:11", "12:30") becomes the comment's timestamp.
        ts ??= InBodyTimestamp(body, thread, ek);

        if (Plugin.Instance?.Configuration.CommentsPostingEnabled == false)
        {
            throw new ApiException(403, "comments_off", "new comments are turned off on this server");
        }

        RateLimit(viewer, "c10s", 1, TimeSpan.FromSeconds(10));
        RateLimit(viewer, "c1h", 20, TimeSpan.FromHours(1));
        var id = _store.InsertComment(thread.ToString(), ek?.ToString(), viewer.Id, parentId, body, ts, req.IsSpoiler, req.IsNsfw, thread.IsFallback, req.ShowRating);
        return GetOne(viewer, id);
    }

    private static readonly System.Text.RegularExpressions.Regex BodyTimeRe =
        new(@"(?<![\d:.])(?:(\d{1,2}):)?([0-5]?\d):([0-5]\d)(?![\d:])", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// First "h:mm:ss" / "m:ss" in the text that fits inside the episode's (or movie's) runtime, as ticks.
    /// Only for comments tied to a playable item; a whole-show comment has no timeline.
    /// </summary>
    private long? InBodyTimestamp(string body, CantvKey thread, CantvKey? episodeKey)
    {
        long? runtime = null;
        if (thread.Kind == KeyKind.Movie)
        {
            runtime = _index.ResolveThread(thread).Select(i => i.RunTimeTicks).FirstOrDefault(t => t is > 0);
        }
        else if (episodeKey is not null)
        {
            runtime = _index.EpisodesOf(thread).Where(e => e.Key == episodeKey.ToString())
                .Select(e => _index.GetItem(e.Id)?.RunTimeTicks).FirstOrDefault(t => t is > 0);
        }

        if (runtime is null)
        {
            return null;
        }

        foreach (System.Text.RegularExpressions.Match m in BodyTimeRe.Matches(body))
        {
            var h = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            var mm = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var ss = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (m.Groups[1].Success && m.Groups[2].Value.Length != 2)
            {
                continue; // "1:5:00" isn't a time
            }

            var ticks = TimeSpan.FromSeconds((h * 3600) + (mm * 60) + ss).Ticks;
            if (ticks <= runtime.Value)
            {
                return ticks;
            }
        }

        return null;
    }

    private CommentRow Owned(Viewer viewer, long id, bool allowAdmin)
    {
        var row = _store.GetComment(id);
        if (row is null || row.DeletedAt is not null)
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        if (row.UserId != viewer.Id && !(allowAdmin && viewer.IsAdmin))
        {
            throw new ApiException(403, "forbidden", "not your comment");
        }

        return row;
    }

    public CommentDto Edit(Viewer viewer, long id, EditCommentRequest req)
    {
        RequireWrite(viewer);
        var row = Owned(viewer, id, allowAdmin: true);
        var body = req.Body is null ? row.Body : CleanBody(req.Body);
        var nsfw = req.IsNsfw ?? row.IsNsfw;
        if (nsfw && !row.IsNsfw && viewer.IsRestricted)
        {
            throw new ApiException(403, "restricted", "this account can't post NSFW comments");
        }

        var setTs = req.ClearTimestamp || req.TimestampTicks is not null;
        var ts = req.ClearTimestamp ? null : CleanTimestamp(req.TimestampTicks);
        if (!setTs && body != row.Body && CantvKey.TryParse(row.MediaKey, out var thread))
        {
            // If the stored timestamp came from the text (or there was none), follow the edited text.
            var ek = row.EpisodeKey is null ? null : ParseKey(row.EpisodeKey);
            var oldDerived = InBodyTimestamp(row.Body, thread, ek);
            if (row.TimestampTicks is null || row.TimestampTicks == oldDerived)
            {
                ts = InBodyTimestamp(body, thread, ek);
                setTs = ts != row.TimestampTicks;
            }
        }

        if (req.ShowRating is not null && req.ShowRating.Value != row.ShowRating)
        {
            _store.SetShowRating(id, req.ShowRating.Value);
        }

        if (body == row.Body && nsfw == row.IsNsfw && (req.IsSpoiler ?? row.IsSpoiler) == row.IsSpoiler && (!setTs || ts == row.TimestampTicks))
        {
            return GetOne(viewer, id);
        }

        _store.EditComment(id, body, req.IsSpoiler ?? row.IsSpoiler, nsfw, ts, setTs);
        if (row.UserId != viewer.Id)
        {
            _store.Log(viewer.Id, "admin_edit", id.ToString(CultureInfo.InvariantCulture), null);
        }

        return GetOne(viewer, id);
    }

    public void Delete(Viewer viewer, long id)
    {
        var row = Owned(viewer, id, allowAdmin: true);
        _store.SoftDelete(id, viewer.Id);
        if (row.UserId != viewer.Id)
        {
            _store.Log(viewer.Id, "delete_comment", id.ToString(CultureInfo.InvariantCulture), row.UserId);
        }
    }

    public List<EditVersionDto> History(Viewer viewer, long id)
    {
        // Same visibility as the comment itself: if the viewer can't read it, they can't read its history.
        var current = GetOne(viewer, id);
        if (current.Deleted || current.Blurred)
        {
            throw new ApiException(403, "hidden", "reveal the comment first");
        }

        var row = _store.GetComment(id)!;
        var list = _store.History(id).Select(h => new EditVersionDto
        {
            Version = h.Version,
            Body = h.Body,
            IsSpoiler = h.IsSpoiler,
            IsNsfw = h.IsNsfw,
            CreatedAt = h.CreatedAt,
        }).ToList();

        // An NSFW old version stays out for viewers who hide NSFW.
        if (viewer.NsfwMode == "hide" && row.UserId != viewer.Id)
        {
            list = list.Where(v => !v.IsNsfw).ToList();
        }

        list.Add(new EditVersionDto
        {
            Version = row.EditCount + 1,
            Body = row.Body,
            IsSpoiler = row.IsSpoiler,
            IsNsfw = row.IsNsfw,
            CreatedAt = row.EditedAt ?? row.CreatedAt,
            Current = true,
        });
        return list;
    }

    public CommentDto Reveal(Viewer viewer, long id)
    {
        if (_store.GetComment(id) is null)
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        _store.AddReveal(id, viewer.Id);
        return GetOne(viewer, id);
    }

    public CommentDto React(Viewer viewer, long id, string? emoji)
    {
        RequireWrite(viewer);
        var current = GetOne(viewer, id);
        if (current.Deleted)
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        if (emoji is null)
        {
            _store.RemoveReaction(id, viewer.Id);
        }
        else
        {
            if (!ReactionSet.Contains(emoji))
            {
                throw new ApiException(400, "validation", "unsupported reaction");
            }

            RateLimit(viewer, "react", 60, TimeSpan.FromMinutes(1));
            _store.SetReaction(id, viewer.Id, emoji);
        }

        return GetOne(viewer, id);
    }

    public CommentDto Vote(Viewer viewer, long id, int value)
    {
        RequireWrite(viewer);
        if (value is < -1 or > 1)
        {
            throw new ApiException(400, "validation", "vote must be 1, -1 or 0");
        }

        var current = GetOne(viewer, id);
        if (current.Deleted)
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        RateLimit(viewer, "vote", 120, TimeSpan.FromMinutes(1));
        _store.SetVote(id, viewer.Id, value);
        return GetOne(viewer, id);
    }

    public void Report(Viewer viewer, long id, ReportRequest req)
    {
        RequireWrite(viewer);
        if (!ReportReasons.Contains(req.Reason))
        {
            throw new ApiException(400, "validation", "unknown reason");
        }

        var row = _store.GetComment(id);
        if (row is null || row.DeletedAt is not null)
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        RateLimit(viewer, "report", 5, TimeSpan.FromHours(1));
        var detail = req.Detail?.Trim();
        if (detail is { Length: > 500 })
        {
            detail = detail[..500];
        }

        _store.InsertReport(id, viewer.Id, req.Reason, string.IsNullOrEmpty(detail) ? null : detail);
    }

    public CommentDto SetPinned(Viewer viewer, long id, bool pinned)
    {
        if (!viewer.IsAdmin)
        {
            throw new ApiException(403, "forbidden", "admin only");
        }

        var row = _store.GetComment(id);
        if (row is null || row.DeletedAt is not null)
        {
            throw new ApiException(404, "not_found", "no such comment");
        }

        if (row.ParentId is not null)
        {
            throw new ApiException(400, "validation", "only top-level comments can be pinned");
        }

        _store.SetPinned(id, pinned ? viewer.Id : null);
        _store.Log(viewer.Id, pinned ? "pin" : "unpin", id.ToString(CultureInfo.InvariantCulture), row.UserId);
        return GetOne(viewer, id);
    }

    public CommentDto SetNsfwByAdmin(Viewer viewer, long id, bool nsfw)
    {
        if (!viewer.IsAdmin)
        {
            throw new ApiException(403, "forbidden", "admin only");
        }

        var row = _store.GetComment(id) ?? throw new ApiException(404, "not_found", "no such comment");
        if (row.IsNsfw != nsfw)
        {
            _store.SetNsfw(id, nsfw);
            _store.Log(viewer.Id, nsfw ? "mark_nsfw" : "unmark_nsfw", id.ToString(CultureInfo.InvariantCulture), row.UserId);
        }

        return GetOne(viewer, id);
    }

    // ------------------------------------------------------------------ ratings

    public int? GetMyRating(Viewer viewer, string key)
    {
        var k = ParseKey(key);
        return _store.GetRating(k.ToString(), viewer.Id);
    }

    public int? SetMyRating(Viewer viewer, string key, int? value)
    {
        var k = ParseKey(key);
        if (!_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "no such title in this library");
        }

        if (value is null)
        {
            _store.DeleteRating(k.ToString(), viewer.Id);
            _store.TouchTaste(viewer.Id);
            return null;
        }

        RequireWrite(viewer);
        if (value < 1 || value > 4)
        {
            throw new ApiException(400, "validation", "rating must be 1 (Ass), 2 (Bad), 3 (I like it) or 4 (I love it)");
        }

        RateLimit(viewer, "rate", 60, TimeSpan.FromMinutes(1));
        _store.SetRating(k.ToString(), viewer.Id, value.Value);
        // Rating a title you'd marked "Not interested" means you watched it after all: the rating replaces the dismissal.
        _store.SetDismissed(k.ToString(), viewer.Id, false);
        _store.TouchTaste(viewer.Id);
        return value;
    }

    // ------------------------------------------------------------------ cursor

    private static string EncodeCursor(CommentRow r)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(r.CreatedAt + "|" + r.Id.ToString(CultureInfo.InvariantCulture)));

    private static (string CreatedAt, long Id)? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var s = Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var bar = s.LastIndexOf('|');
            return (s[..bar], long.Parse(s[(bar + 1)..], CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException)
        {
            throw new ApiException(400, "validation", "bad cursor");
        }
    }
}
