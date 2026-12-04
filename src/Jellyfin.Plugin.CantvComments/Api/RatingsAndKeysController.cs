using Jellyfin.Plugin.CantvComments.Keys;
using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

[ApiController]
[Authorize]
[Route("cantv")]
public sealed class RatingsAndKeysController : CantvControllerBase
{
    private readonly CommentService _svc;
    private readonly ViewerFactory _viewers;
    private readonly KeyIndex _index;
    private readonly Data.Store _store;
    private readonly ExternalRatingsService _external;

    public RatingsAndKeysController(CommentService svc, ViewerFactory viewers, KeyIndex index, Data.Store store, ExternalRatingsService external)
    {
        _svc = svc;
        _viewers = viewers;
        _index = index;
        _store = store;
        _external = external;
    }

    /// <summary>Shared contract route: Jellyfin item id → provider-id key. Works with API keys too.</summary>
    [HttpGet("key/{itemId}")]
    public ActionResult Key([FromRoute] Guid itemId)
    {
        var item = _index.GetItem(itemId);
        var key = item is null ? null : _index.GetKey(item);
        if (key is null)
        {
            return Error(404, "not_found", "no movie, series, season or episode with that id");
        }

        return Json(new KeyDto
        {
            Key = key.ToString(),
            IsFallbackKey = key.IsFallback,
            Kind = key.Kind.ToString().ToLowerInvariant(),
            ThreadKey = key.ThreadKey.ToString(),
            SeasonKey = key.Kind == KeyKind.Season ? key.ToString() : key.SeasonKey?.ToString(),
            EpisodeKey = key.Kind == KeyKind.Episode ? key.ToString() : null,
        });
    }

    [HttpGet("ratings/{mediaKey}")]
    public ActionResult GetRating([FromRoute] string mediaKey)
        => Run(_viewers, v =>
        {
            var k = CommentService.ParseKey(mediaKey);
            return new { mine = _svc.GetMyRating(v, mediaKey), notInterested = _store.IsDismissed(k.ToString(), v.Id) };
        });

    /// <summary>
    /// Server review. Ratings are 4 tiers (1 Ass · 2 Bad · 3 I like it · 4 I love it). liked = % who picked I like it or
    /// I love it (the number to show); tiers = how many picked each; avg is on the 1–4 scale (scale = 4), avg10 on 1–10.
    /// </summary>
    [HttpGet("ratings/{mediaKey}/summary")]
    public ActionResult Summary([FromRoute] string mediaKey) => Run(_viewers, v =>
    {
        var k = CommentService.ParseKey(mediaKey);
        if (!_index.ThreadExists(k))
        {
            throw new ApiException(404, "not_found", "no such title in this library");
        }

        var (avg, count) = _store.RatingSummary(k.ToString());
        var t = _store.RatingTiers(k.ToString());
        return new
        {
            liked = count == 0 ? (int?)null : (int)Math.Round(100.0 * (t[3] + t[4]) / count),
            tiers = new { ass = t[1], bad = t[2], like = t[3], love = t[4] },
            avg = avg is null ? (double?)null : Math.Round(avg.Value, 1),
            avg10 = avg is null ? (double?)null : Math.Round(1 + ((avg.Value - 1) * 3), 1),
            count,
            scale = 4,
            mine = _store.GetRating(k.ToString(), v.Id),
        };
    });

    /// <summary>IMDb / Rotten Tomatoes / Metacritic, server-side (Jellyfin's OMDb cache first). Never called from browsers to OMDb.</summary>
    [HttpGet("ratings/{mediaKey}/external")]
    public async Task<ActionResult> External([FromRoute] string mediaKey, CancellationToken ct)
    {
        if (_viewers.From(User) is null)
        {
            return Error(401, "unauthorized", "sign in as a user");
        }

        if (!CantvKey.TryParse(mediaKey, out var k) || !_index.ThreadExists(k))
        {
            return Error(404, "not_found", "no such title in this library");
        }

        return Json(await _external.GetAsync(k, ct).ConfigureAwait(false));
    }

    [HttpPut("ratings/{mediaKey}")]
    public ActionResult SetRating([FromRoute] string mediaKey, [FromBody] RatingRequest body)
        => Run(_viewers, v => new { mine = _svc.SetMyRating(v, mediaKey, body.Value) });

    [HttpDelete("ratings/{mediaKey}")]
    public ActionResult DeleteRating([FromRoute] string mediaKey)
        => Run(_viewers, v => new { mine = _svc.SetMyRating(v, mediaKey, null) });
}
