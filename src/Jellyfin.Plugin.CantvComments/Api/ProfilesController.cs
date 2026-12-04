using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

[ApiController]
[Authorize]
[Route("cantv/profiles")]
public sealed class ProfilesController : CantvControllerBase
{
    private readonly ProfileService _profiles;
    private readonly ViewerFactory _viewers;

    public ProfilesController(ProfileService profiles, ViewerFactory viewers)
    {
        _profiles = profiles;
        _viewers = viewers;
    }

    /// <summary>
    /// A user's profile as the caller may see it ("me" = yourself). Sections the owner hid are left out
    /// (the owner and admins still get them, with hiddenSections listing which ones others can't see).
    /// </summary>
    [HttpGet("{userId}")]
    public ActionResult Get([FromRoute] string userId) => Run(_viewers, v => _profiles.Get(v, userId == "me" ? v.Id : userId));
}
