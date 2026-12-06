using Microsoft.AspNetCore.Http;

namespace Bss.Athletes.Services;

/// <summary>Response headers of the share-link commands, set before the handler can fail, so a 404 carries them too.</summary>
public sealed class SharedLinkHeaders(IHttpContextAccessor httpContextAccessor)
{
    /// <summary>Not kept by the browser or any cache: the answer carries a child's card or a bearer code.</summary>
    public void NoStore()
    {
        if (httpContextAccessor.HttpContext is { } httpContext)
        {
            httpContext.Response.Headers.CacheControl = "no-store";
        }
    }

    /// <summary>Not indexed or followed by search engines.</summary>
    public void NoIndex()
    {
        if (httpContextAccessor.HttpContext is { } httpContext)
        {
            httpContext.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        }
    }
}
