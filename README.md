# ModularBlazor.Module.Readers

[العربية](README.ar.md)

Readers is a runtime module of the [ModularBlazor](https://github.com/soft-square-net/ModularBlazor.Platform) newsroom.
It sends **published** posts one way to the public [Readers service](https://github.com/soft-square-net/ModularBlazor.Readers)
in the cloud. The newsroom stays on-premises and takes no requests from the public.

```
Content, ContentDesigner, names (on-prem) ─► Module.Readers ─► outbox ─► broker ─► bridge ─► Readers service (cloud)
```

## What leaves, and what never does

**Only what an anonymous reader can already get from Content.** The text of a document comes from one place, Content's
anonymous `GET /public/{publicId}?culture=`. An event only puts a post in the export queue. What is sent is decided at
export time:

1. The post is read from `/public`. If Content does not serve it, nothing of it is sent. If it was sent before, it is
   removed.
2. After the names, files and views are read, `/public` is read once more. If the post changed meanwhile, nothing is
   sent and the export runs again.
3. The messages and the post's export state are saved in one transaction. If the post was queued again meanwhile, that
   save fails and nothing is sent.

So a draft cannot leave, whatever an event says and however late it arrives. While the desk re-approves a published post,
readers keep the last published version.

Also never sent:

- **User ids and email addresses.** Authors are the names the post itself shows (a field that means `author` or
  `creator`). A value that looks like an address or an id is left out. Content's events name users; the module does not
  read those fields. An author record goes out only while Content gives it to anyone, without the member it is about.
- **Private files.** A picture is sent only when Storage serves it anonymously. A signed-in file address in a rendered
  view is replaced by the public one, or removed.
- **Secrets.** The site settings have no secret fields. CDN keys belong to the cloud service's configuration.

A tenant without ContentDesigner or Storage is exported all the same: the post goes out without designed views or
pictures, and the Export page says so. If Content does not answer, nothing is sent and nothing is removed; the export is
tried again.

`document` is Content's published JSON for that culture, unchanged. Whatever editors put in a field's value is in it.

## The events

The wire format is the module's own copy (`UseCases/Contract/ReadersContract.cs`); nothing is shared with the service.
The envelope is the platform's `IntegrationEnvelope`, with `source` = `readers`.

| Event | When |
| --- | --- |
| `readers.document-upserted.v1` | A published post is exported: one per culture of the site that has text |
| `readers.document-removed.v1` | The post left the public side (all cultures, or one translation) |
| `readers.taxonomy-changed.v1` | An Organization unit that is a section was renamed |
| `readers.author-changed.v1` | A published author record of Content was saved or withdrawn, and with a resync: names, biography, photo, links, and the ids the posts name the author by |
| `readers.site-settings-changed.v1` | The site settings were saved |
| `readers.breaking.v1` | Someone chose **Send as breaking** |
| `readers.concepts-changed.v1` | With each export: the labels (preferred, alternate, hidden, per language) and related ids of the post's Keywords concepts, for the public search |

**For native apps** each upsert also carries:

- `views.blocks`: the body as structured blocks (`{v:1, blocks:[...]}`; shape in the Readers service README, "Blocks"),
  built from the starter blocks (`block.body`, `block.section`, `block.heading`, `block.text`, `block.paragraph`,
  `block.quote`, `block.image`, `block.gallery`, `block.video`, `block.audio`). A paragraph's formatted HTML becomes
  paragraphs, headings, lists and quotes with bold, italic and link spans; scripts and their text are dropped; links
  only to http(s), mailto and site paths. A block whose file is not public is left out.
- `readingMinutes` (about 180 words a minute in Arabic, 200 otherwise), `archived`/`archivedAt` (from Content's
  `archivedAt` once it serves one), and `media[].sizes`: Storage's renditions of a public image (webp), smallest first.

The site settings also send `branding` (logo, main and accent color) and `navigation` (sections and categories, in
order, with names); the Settings page edits the branding, `PUT /api/readers/settings` also takes the navigation.

`data.version` is a 64-bit number the module assigns (about Unix milliseconds, taken before it reads anything). It only
grows for a post, so the receiver applies a message only when it is newer than what it has.

The module listens to `content.post-state-changed.v1`, `content.post-changed.v1`,
`content.post-categories-changed.v1`, `content.post-unit-changed.v1`, `content.author-changed.v1`,
`org.unit-updated.v1`, and, from a Content that
has them, `content.post-published.v1`, `content.post-updated.v1` and `content.post-unpublished.v1`. The last three add:

- a translation added or removed on a published post is exported at once;
- `redirectsFrom`: the post's earlier addresses, so the service answers 301;
- the removal's reason, `unpublished` or `takedown`. If the reason arrives after the removal was sent, the removal is
  sent once more with it.

With an older Content, those three are missing: a translation change is exported with the post's next change or a
resync, `redirectsFrom` is empty and the reason is always `unpublished`.

### Withdrawn files (MD3)

When Storage withdraws a file, Content replaces it in the live posts with a placeholder and raises
`content.post-updated.v1` (change `asset-withdrawn`), so the post is exported again. In that document:

- the file's `media` entry has `url: null`, no `alt` or `sizes`, and `withdrawn: {reason, at}`
  (`reason`: `legal`, `rights` or `editorial`). `id`, `role` and the size (when known) stay, so a withdrawn lead image
  keeps its place;
- its `image`, `video` or `audio` block has `url: null`, `withdrawn`, `mediaId` and the size, without caption, alternative
  text or credit; a gallery still names it in `mediaIds`.

Entries without a withdrawn file have no `withdrawn` property. Readers drop their cached copies of that id and show
"Image withdrawn". Posts Content could not find (no hold on the file) are not corrected; the file's address then answers
`410 Gone` all the same. Update the Readers service before or together with this module.

## The pages

The **Readers** menu, in Arabic (right to left) and English:

- **Export** (`/readers/export`, `readers.read`): how many posts are published, waiting, failed and removed; each post's
  state, last error and warnings (a name that could not be read, a file that is not public). With `readers.admin`:
  **Export again** for one post, and **Resync** for all of them. With `readers.breaking.send`: **Send as breaking**.
- **Settings** (`/readers/settings`, `readers.admin`): the site's name per language, its hosts, its languages and
  default language, the CDN's purge kind, and **Reader formats** (below).

**Reader formats** (Personalized Formatter F3) tell the public site how it may choose a post's format for a reader. A
format is a page display of the post's kind in DynamicFields: `full` (Standard) or `full-{name}`.

| Setting | Values |
| --- | --- |
| Consent mode | `off` (always the post's page) · `contextual` (default: device, language and the post; nothing stored, sent or asked) · `personalized` (asks; with consent, a profile kept in the reader's browser) · `measure` (as personalized, and a consented browser sends one anonymous count a view to Readers) |
| Exploration | Percent of consented readers shown another allowed format, 0 to 50 (default 10) |
| Allowed formats | The starters (Visual, Skim, Long read, Listen), the site's own formats (its post kinds' published `full-*` page displays, with their DynamicFields titles, read through Content's kinds and DynamicFields with the module's service client), and other `full-*` keys typed in; `full` is always allowed. At most 20 |

They are sent in `readers.site-settings-changed.v1` as `formats: { consent, exploration, allowed }`; the readers service
and Module.Site keep them. Settings saved before F3 read as the defaults, and saving without `formats` keeps the stored
ones.

**Nothing is exported until the site settings are saved.** After the first save, and after a change of hosts or
languages, run a **Resync**.

**Resync** reads Content's event feed for every post that was ever published, and queues it. Posts leave a few at a time
(`Readers:ResyncBatchSize` each `Readers:ExportInterval`), behind posts that have news. One resync runs at a time, and a
new one starts at the earliest a minute after the last.

**Send as breaking** happens only by that button (or its API call), never by publishing. The post must be public in the
chosen language at that moment. The same post and language cannot be sent again within `Readers:BreakingRepeatDelay`.

## API

Under `/api/readers`, for a signed-in caller in a tenant.

| Method and route | Permission |
| --- | --- |
| `GET /status` | `readers.read` |
| `GET /posts?filter=&page=&pageSize=`, `GET /posts/{postId}` | `readers.read` |
| `POST /posts/{postId}/export` | `readers.admin` |
| `POST /resync` | `readers.admin` |
| `GET /settings`, `PUT /settings` | `readers.admin` |
| `GET /settings/formats` (the site's own formats; `read` false when Content or DynamicFields could not be asked) | `readers.admin` |
| `POST /posts/{postId}/breaking` `{ culture }` | `readers.breaking.send` |

`readers.admin` and `readers.breaking.send` act on the whole site, so they must be granted **for the whole tenant**. A
grant for one section or unit is refused. No permission includes `readers.breaking.send`.

## Setting up

### The service client

The export runs in the background, with no user's token. The module signs in with its own client (client credentials,
scope `api`). Register one in the identity service and, **in each tenant**, grant its subject (the client id) these
permissions for the whole tenant:

| Permission | Used for | Without it |
| --- | --- | --- |
| `content.events` | Resync: Content's event feed | Resync stops with "denied" |
| one Content permission that sees all posts, such as `content.editor` | A post's other categories and its unit | Only what events said is used |
| `dynamicfields.read` | Which fields are pictures, keywords and authors | No pictures, keywords or authors |
| `keywords.read` | Keyword labels | No keywords |
| `taxonomies.read` | Section names from terms | No section from a term |
| `org.read` | Section names from units | No section from a unit |

Published text, rendered views and public files are read anonymously. Content has no permission that only reads every
post: the one you grant also allows its own action. The module only sends `GET` requests.

### Module settings

Change them on the Host Modules page (or as a host override, `Modules:Settings:readers:...`).

| Setting | Meaning | Default |
| --- | --- | --- |
| `Readers:ApiBaseUrl` | The gateway the module reads the other modules through. **Set it** | `http://localhost:5080` |
| `Readers:MediaBaseUrl` | Where readers load public files: `{MediaBaseUrl}/api/storage/public/{tenant}/{fileId}/media` | the API base URL |
| `Readers:ServiceAuthority`, `:ServiceClientId`, `:ServiceClientSecret` | The service client above. Keep the secret out of source control | empty |
| `Readers:ExportInterval` | How often the queue is looked at | 2 s |
| `Readers:ExportBatchSize` | Posts with news per tick, per tenant | 10 |
| `Readers:ResyncBatchSize` | Posts of a resync per tick, per tenant (its rate limit) | 5 |
| `Readers:ResyncFeedPageSize` | Feed events a resync reads per tick (at most 500) | 500 |
| `Readers:BreakingRepeatDelay` | The pause before the same breaking news can be sent again | 1 minute |
| `Readers:MaxPageSize` | The export list's largest page | 100 |

`MediaBaseUrl` must be reachable by readers. The newsroom's own address usually is not: point it at a CDN or a proxy
that forwards only `/api/storage/public/`. The same applies to stylesheet or AMP links inside rendered views.

### The bridge

The module publishes through the platform's outbox to the on-prem broker. The broker topology then carries `readers.#`
to the cloud, one way: see [docs/bridge.md](docs/bridge.md).

## Known limits

- A design published in ContentDesigner, and a renamed category, term or keyword, send no event the module can use. Run
  a resync, or **Export again**. Only a renamed Organization unit is sent by itself.
- Content does not say which language a post's own text is in. It is sent as the site's default language when that is
  not one of the translations, else as the only language that is none.
- A post without a public address is sent with the permalink `/p/{publicId}`.
- Keywords sends no events: a concept's new synonym reaches the public search with the next export of a post that has
  it, or a resync.

## Layout

```
src/WebApi.Modules.Readers.Core/             export state, site settings, resync, breaking news
src/WebApi.Modules.Readers.UseCases/         the exporter and its rules, the wire contract, event handlers, commands and queries
src/WebApi.Modules.Readers.Infrastructure/   EF Core (4 engines), HTTP clients of the other modules, the export worker
src/WebApi.Modules.Readers.Web/              entry assembly: IRuntimeModule and the endpoints
src/openapi/readers.json                     the module's OpenAPI document
src/WebApi.Modules.Readers.Client/           typed API client (NSwag), a hidden client module
src/Module.Readers/                          the Blazor client module: the pages and their Arabic texts
tests/                                       unit, integration (SQLite, and unloading the module) and client tests
playground/                                  Aspire app host for local development
docs/                                        the bridge to the cloud
```

## Building

```powershell
dotnet build
```

```powershell
dotnet test
```

The platform packages come from the soft-square-net GitHub Packages feed, which needs a token to restore even though
the packages are public: create a personal access token (classic) with `read:packages` and put it in the environment
as `GITHUB_PACKAGES_TOKEN` (`NuGet.Config` reads it). The platform version is pinned once, in `global.json`.

Add a migration for every database engine after a model change, with the script of a
[ModularBlazor.Platform](https://github.com/soft-square-net/ModularBlazor.Platform) checkout:

```powershell
./src/WebApi/scripts/Add-Migration.ps1 -Project <this repo>/src/WebApi.Modules.Readers.Infrastructure -Name <Name> -MigrationsDir Data/Migrations -Namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Data.Migrations
```

After an endpoint change, export the OpenAPI document again and build, which regenerates the typed client; commit both:

```powershell
./src/WebApi/scripts/Export-ModuleOpenApi.ps1 -Project <this repo>/src/WebApi.Modules.Readers.Web -ModuleId readers -Output <this repo>/src/openapi/readers.json
```

## Installing

The server part is the build output of `WebApi.Modules.Readers.Web` (`bin/<Configuration>/net10.0`). Zip it, upload it
on the Host Modules page and activate it: the migrations run per tenant and the routes appear under `/api/readers`.
Then upload the client parts on the Client Modules page, the API client first:
`soft.square.net.WebApi.Modules.Readers.Client.dll`, then `soft.square.net.Module.Readers.dll`.

## Developing

`playground/` is an Aspire app host: PostgreSQL, RabbitMQ, the identity service, one WebApi and the Blazor client with
this module. It builds the platform from a checkout next to this repository (`../Platform`, or
`-p:PlatformRoot=<path>/`).

It loads this module alone, which shows the pages, the settings and the permissions. To export posts, Content and
DynamicFields must run in the same platform: give their built checkouts with
`Playground:Content` and `Playground:DynamicFields`.

```powershell
dotnet run --project playground --launch-profile dev
```

It uses the platform lab's ports (identity 5090, API 5080, client 5070). Sign in on http://localhost:5070 as
`acme-admin@modular.local` (the password is in the platform's identity settings for Development) and open **Readers**.

For the export's names and filing, give the playground a service client secret (any value you make up; it stays in
your user-secrets), then grant the subject `readers-exporter` the permissions above in tenant `acme`
(`POST /api/identity/grants`, as the tenant's administrator):

```powershell
dotnet user-secrets set Playground:ServiceClientSecret <value> --project playground
```
Data stays in the Docker volume `readers-playground-data` and in `playground/.data`.

## Branches

Trunk-based: `main` always builds an installable module; short-lived feature branches; a release is a tag such as
`v1.2.0`.
