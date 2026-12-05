using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Meilisearch;

[Route("meilisearch")]
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
// Jellyfin 12's Swagger generator rejects plugin actions without an explicit tag.
[Tags("Meilisearch")]
public class Controller(MeilisearchClientHolder clientHolder) : ControllerBase
{
    [HttpGet("status")]
    public async Task<ActionResult> GetStatus()
    {
        await Plugin.Instance!.Indexer.UpdateIndexStats();
        return new JsonResult(new
        {
            meilisearch = clientHolder.Status,
            meilisearchOk = clientHolder.Ok,
            averageSearchTime = $"{Plugin.Instance!.AverageSearchTime}ms",
            indexStatus = Plugin.Instance.Indexer.Status
        });
    }

    [HttpGet("reconnect")]
    public async Task<ActionResult> Reconnect()
    {
        // A reload that is already running reconnects too, so it is joined rather than run again.
        if (!clientHolder.Ok) await Plugin.Instance!.TryCreateMeilisearchClient(applyLatest: false);
        return await GetStatus();
    }

    [HttpGet("reindex")]
    public async Task<ActionResult> Reindex()
    {
        await Plugin.Instance!.Indexer.Index();
        return await GetStatus();
    }
}
