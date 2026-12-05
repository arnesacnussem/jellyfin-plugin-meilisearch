# Meilisearch Plugin for Jellyfin

A plugin for Jellyfin that improves search by utilizing Meilisearch as a search engine. Search logic is offloaded to a Meilisearch instance, and the response from Jellyfin is modified 

Improved:
* Speed
* Results _([fuzzy matching](https://en.wikipedia.org/wiki/Approximate_string_matching), typos)_

> [!NOTE]
> As long as your client uses `/Items` endpoint for search, it should be supported seamlessly _I guess_

> Inspired by [JellySearch](https://gitlab.com/DomiStyle/jellysearch).

---

### Setup instructions

1. **Setup a Meilisearch instance** _(maybe a hosted one in the cloud will also work, but I don't recommend)_
    - Docker is recommended. Example `docker-compose.yml`:
       ```
       services:
          meilisearch:
            container_name: meilisearch
            image: getmeili/meilisearch:v1.34 # older versions may have compatibility issues
            restart: unless-stopped
        
            environment:
              MEILI_ENV: production
              MEILI_NO_ANALYTICS: "true"
              MEILI_MASTER_KEY: super-secret-key
        
            volumes:
              # meilisearch's data
              - ./data:/meili_data
        
            ports:
              - 7700:7700
       ```
3. **Install the Meilisearch plugin**
    - In Jellyfin:
        1. Add the plugin Repository:
            ```
            https://raw.githubusercontent.com/arnesacnussem/jellyfin-plugin-meilisearch/refs/heads/master/manifest.json
            ```
        2. Install the Meilisearch plugin
        3. Restart Jellyfin Server

4. **Configure the Meilisearch plugin**
   - In Meilisearch plugin's page:    
       1. **Meilisearch URL**: URL to your Meilisearch instance, as seen by Jellyfin _(example: `http://meilisearch:7700`)_
       2. **Meilisearch Api Key**: API key to access your Meilisearch instance _(if required)_ _(example: `super-secret-key`)_
       3. Click `Save`
       4. The plugin's page should show a healthy status
           - Example:
              ```
              {
                  "meilisearch": "Server: available",
                  "meilisearchOk": true,
                  "averageSearchTime": "0ms",
                  "indexStatus": {
                    "Items": "20569",
                    "LastIndexed": "1/28/2026 4:10:01 PM",
                    "Documents": "20569",
                    "IsIndexing": "False"
                  }
                }
              ```

> [!NOTE]
> You can also set the environment variables in Jellyfin, to configure the plugin without editing the Jellyfin UI: `MEILI_URL` and `MEILI_MASTER_KEY`

> [!NOTE]
> If you want share one Meilisearch instance across multiple Jellyfin instance, you can fill the `Meilisearch Index Name`, if leaving empty, it will use the server name.

5. Test Meilisearch plugin search
    1. Try Jellyfin search
    2. Issues? Check **Jellyfin's logs** and **Meilisearch's logs**

    ---

Index will update on following events:

- Server start
- Configuration change
- Library scan complete
- Update index task being triggered

Each of these rebuilds the index: the plugin writes all items into a temporary `<index>_rebuild` index, swaps it with
the live one and deletes the old documents, so items removed from Jellyfin do not stay in search. Items removed between
reindexes, such as Live TV programmes replaced by a guide refresh, are deleted from the index within a few seconds.
Items added or updated between reindexes, such as a newly imported episode, are indexed within a few seconds too.
If the API key is not the master key, it needs the `indexes.create`, `indexes.delete` and `indexes.swap` actions in
addition to document access.

`Items` is the number of items read from Jellyfin on the last reindex, and `Documents` is the number of documents
currently in the Meilisearch index.

---

### How it works

On **Jellyfin 12.0** (the version this build targets), the core feature is implemented as a Jellyfin search
provider (`IExternalSearchProvider` / `ISearchProvider`), which Jellyfin discovers via
`GetExports<ISearchProvider>()`. It registers with a higher priority than the built-in SQL search provider,
so search queries are served by Meilisearch first.

Because this hooks into Jellyfin internals, it only supports specific Jellyfin versions, and the mechanism
has changed over time: on Jellyfin 10.11 it used an `IItemRepository` decorator instead of a search provider.

---

### Running the tests

```shell
dotnet test --project tests/Jellyfin.Plugin.Meilisearch.Tests
```

Tests that need a Meilisearch server start one in Docker (`getmeili/meilisearch`, through Testcontainers). Without
Docker they are skipped, except when the `CI` environment variable is set, where they fail instead. To test another
Meilisearch version, set `MEILISEARCH_IMAGE`, for example `getmeili/meilisearch:v1.12.0`.

---

###

I've seen JellySearch, which is a wonderful project, but I don't really like setting up a reverse proxy or any of that hassle.

So I am writing this, but it still requires a Meilisearch instance.

At this moment, only search queries are handled by this plugin, but it still improves a lot on my 200k items library.
