# Visibility and statistics

> ¿Prefieres español? Lee la versión en [español](visibility.es.md).

How we measure who reaches the website and who downloads the app, and where it is worth being listed so
more people find it. The app has no telemetry and none will be added unless it is optional and explicit:
only the website and what GitHub already publishes are measured here.

## What is measured, and with what

| What | Tool | What it stores |
| --- | --- | --- |
| Website visits, country, language, device, where visitors come from | [GoatCounter](https://www.goatcounter.com) | No cookies, no banner, no IP stored. Free for non-commercial projects. |
| Clicks on Download (per OS), GitHub, Issues, language switch | GoatCounter events (`data-goatcounter-click` in `web/index.html`) | One counter per button, no personal data. |
| Which guide leads to a download | Events `guia-<id>-cta`, `guia-<id>-descarga-win/linux/mac`, `guia-<id>-mas-<other>` and `guia-<id>-landing` | Same: one counter per button and per guide. |
| Real downloads of each installer | GitHub Releases counters | Cumulative total per file. |
| Repository views, clones and referrers | GitHub traffic API | Only the last 14 days. |

A click on "Download" is not a download: the person can cancel on GitHub. **Real downloads** come from the
release counters; clicks are for comparing buttons and systems.

## Setup (once)

1. **GoatCounter.** Create the account at goatcounter.com with the code `mc-serverlauncher` (the site
   already points to `https://mc-serverlauncher.goatcounter.com`). If that code is taken, pick another one,
   change it in `web/index.html` (one line with `data-goatcounter`) and run `python web/_i18n/build.py`.
   Optional: under *Settings → Site* enable "Allow adding visitors to this site..." for a public dashboard,
   a nice transparency gesture.
2. **Daily GitHub snapshot.** The `stats.yml` workflow saves downloads and stars every day on the `stats`
   branch. To save traffic as well it needs a secret: create a personal access token with write access to
   this repository and store it under *Settings → Secrets and variables → Actions* as `TRAFFIC_TOKEN`.
   The traffic API refuses the token GitHub gives to workflows.
   To bring the website visits into the same snapshot, create a GoatCounter API token (*Settings → API*,
   only "Read statistics", only this site) and store it as the secret `GOATCOUNTER_TOKEN`.
3. **Run it now** instead of waiting until tomorrow: *Actions → Daily statistics snapshot → Run workflow*.

## Reading the data

```bash
git fetch origin stats
git worktree add ../stats-data origin/stats
python tools/stats_report.py ../stats-data
```

It shows downloads per system and version, growth over 7 and 30 days (`n/d` until snapshots that old
exist), repository views and where they come from. The CSV files (`downloads.csv`, `checksums.csv`, `repo.csv`,
`views.csv`, `clones.csv`, `referrers.csv`, `paths.csv`) open directly in a spreadsheet.

`checksums.csv` tells updates from new downloads: when the app updates itself it also fetches the checksum of
its package (`SHA256SUMS.txt` on Windows, `<package>.sha256` on Linux and macOS), and hardly anybody else does.
It is an estimate, because bots fetch every file of a release a couple of times; on macOS they are most of
the count. Look at how it grows rather than at the total.

## Where to be listed

- **Google Search Console**: already verified. Check *Performance* to see which searches show the site.
- **Bing Webmaster Tools** (what Edge uses): sign in with the same Google account and **import** the
  property from Search Console. `web/_i18n/ping-indexnow.py` already notifies Bing of changes via IndexNow.
- **AlternativeTo**: the listing still shows screenshots of the old design. Replace them with the ones in
  `docs/screenshots/` and refresh the description with what is new. Changes need a signed-in account
  (*Suggest changes*), so they cannot be automated.
- **Package managers**: being installable with `winget install` is free, trusted discovery. The app has been
  there since 1.24.1 as `JuanP-G.MC-ServerLauncher`; the README and the website give the command. Every release has
  to be sent again, or winget keeps offering the previous one: step 9 of *Release a new version* in
  [Contributing](contributing.md). Scoop and Chocolatey work along the same lines and are still to do.
- **Listings with their own traffic**: Softpedia, MajorGeeks, SourceForge, Flathub (for the AppImage).
- **Communities**: r/admincraft, r/Minecraft (mind each one's self-promotion rules), Modrinth.

## AI assistants

Since late October 2026 people also arrive from ChatGPT (`chatgpt.com` among GoatCounter's referrers, and
among the repository's). The assistants that search the web do not have an index of their own for
everything: ChatGPT and Copilot lean largely on Bing, Gemini and Google's AI Overviews on Google, and
Claude on Brave Search. So being well indexed in each search engine is most of the work; the rest is
being talked about on sites they read (Reddit, forums, AlternativeTo, lists on GitHub, YouTube).

- **Bing Webmaster Tools → AI Performance** (beta) counts how often Copilot and its partners cite the site,
  per page and per question. Measured on 2026-12-10: 901 citations in three months.
- **Google indexing** is the weak spot: on 2026-12-10 Google had 10 of the 30 pages indexed and most guides
  marked "Crawled/Discovered — currently not indexed". Links from other sites are what usually moves it;
  the READMEs link the guides for that reason.
- **`web/llms.txt`** is a plain-text summary for assistants ([llmstxt.org](https://llmstxt.org)): what the
  app is, the guides in every language, the features and the FAQ. `guides.py` writes it from the English
  landing page and the guides, so it is never edited by hand. Few assistants are known to read it yet; it
  costs nothing to keep.
- `robots.txt` lets every crawler in, assistant crawlers included. Blocking them would also remove the site
  from their answers.

## The brand name in search engines

Measured on 2026-12-02. Searching for "mc server launcher" puts the site near the top (average position
2.4 in Search Console over three months). Written as one word, "mcserverlauncher", Google suggests the
spaced spelling and, if you insist on the joined one, the site is not on the first page: that exact name
belongs to another project ([MCServerLauncher](https://github.com/MCSLTeam/MCServerLauncher-Future), by
MCSLTeam). Bing does rank the site first. What the site now does: `alternateName` with the spelling "MC Server Launcher"
in the structured data, a "What is MC Server Launcher?" question (which says it is unrelated to MCSL and to the apps
called MC Server Manager), and links to the YouTube channel and the
AlternativeTo listing (`sameAs`). Since 2026-12-10 there is also an `Organization` block with the logo
(`web/assets/brand-logo.png`): ChatGPT once showed the image of "MC Server Manager by Natchland" when talking
about this app. That file is the regular logo and does not change with the seasonal icons (like the Christmas one),
so search engines always see the same image. None of this guarantees winning the joined name; links and mentions from
other sites, and an own domain carrying the brand, weigh more.

In Google's results the site was still labelled **Vercel** on 2026-12-30, instead of the brand. Google picks that
name by itself; what it recommends when it does not use the preferred one is to give the domain as an alternative,
so `mc-server-launcher.vercel.app` is in the `alternateName` of the `WebSite` block. It can take weeks to show, and
a subdomain of `vercel.app` may never get rid of it: an own domain would.

## How each search engine sees the site

Measured on 2026-12-30, three months:

| | Google | Bing |
| --- | --- | --- |
| Pages indexed | 8 of the 30 it knew (the report runs a few days late) | 30 |
| Clicks / impressions | 62 / 1,640 | 65 / 3,000 |
| Links from other sites | 4 (GitHub and AlternativeTo) | none listed |
| Cited by its assistant | not measured | 1,100 times |

Google reports no errors, only "Discovered" and "Crawled - currently not indexed": it knows the pages and does not
think them worth it yet. What changes that is links from other sites, not more pages. **Do not add guides while
most of the existing ones are out of the index.** Brave has the site too, and DuckDuckGo uses Bing's results.
The documentation on GitHub Pages gave no results in Google.

**One address per page.** Every page ends in `/`, and `"trailingSlash": true` in `web/vercel.json` sends the address
without it to the right one. Until 2026-12-30 both answered, and since the links between pages are relative, the
guides linked from `/en` or `/guias/<slug>` led to addresses that do not exist; Bing had collected several. Do not
turn on `cleanUrls`: it would redirect the file that proves to Google who owns the site.

**`x-default` is English.** It is the page offered to whoever speaks none of the five languages, and the site shows
up in 98 countries.

**Titles of up to 60 characters and descriptions of up to 155**, which is about what fits in a result; `build.py`
only rejects what is far too long. A guide's title leaves the brand out so that all its room goes to what people
search for: the description carries it. Do not count on the engine showing the name apart (Google still says
"Vercel", see *The brand name in search engines*). The landing pages do keep it, because people search for the brand.

## Stars on GitHub

They are asked for with a plain link: under the downloads and at the end of the landing page
(`descargas-estrella` and `final-estrella` events in GoatCounter) and in the README. Stars are never given
automatically: it would need write access to each person's account, it goes against GitHub's rules on
inauthentic activity, and it would break the trust that having no telemetry is meant to protect.

## Guides for specific searches

The landing competes for "Minecraft server", a very crowded search. The guides target long, specific
searches, where a dedicated page can win. There are six, each in all five languages (30 pages), and one page per
language that gathers them (`/guias/`, `/en/guides/`, `/de/guides/`, `/fr/guides/`, `/pt/guides/`):

| Guide (`id`) | Search it answers | English |
| --- | --- | --- |
| `mods` | make a Minecraft server with mods | `/en/guides/make-minecraft-server-with-mods/` |
| `gratis` | host a free server without port forwarding | `/en/guides/host-free-minecraft-server-no-port-forwarding/` |
| `dormir` | server that stops itself when empty | `/en/guides/minecraft-server-stops-itself-when-empty/` |
| `descargar` | download the Minecraft server (official jar) | `/en/guides/download-minecraft-server-jar-official/` |
| `comparativa` | best Minecraft server manager for Windows | `/en/guides/best-minecraft-server-manager-windows/` |
| `entrar` | how to join a friend's server, and what each error means | `/en/guides/join-minecraft-server-errors/` |

`entrar` is also the page the app's **Invite** message links to (`AppLinks.JoinGuide`): when a slug changes, change it
there too (`InvitationTests` checks it) and leave a redirect, because the link is already in people's chats. It never
receives the address of the server.

Spanish lives at `/guias/<slug>/` and the other languages at `/de/guides/`, `/fr/guides/` and
`/pt/guides/`. Each page has its own title, description, `canonical`, `hreflang` (all five versions plus
`x-default`) and structured data (`Article`, `HowTo`, `FAQPage` and `BreadcrumbList`; `comparativa` has no `HowTo` because it is not a procedure). Google no longer
shows the `HowTo` and `FAQPage` rich results for most sites, but the data still helps it understand the page.
The page that gathers them is a `CollectionPage` with the guides as an `ItemList`. App, site and publisher are the
same three `@id`s everywhere (`#app`, `#website`, `#organization`), so a search engine or an assistant reads the 40
pages as one project.

**Where the text lives.** Each guide is a single file, `web/_i18n/guides/<id>.json`, with all five
languages inside; Spanish sets the structure (blocks, steps and questions). The pages are not edited by
hand. `python web/_i18n/build.py` generates the landing, the translations and the guides in one go, and the
template cuts the stylesheet, scene, bar, downloads and footer out of the already-translated landing, so the
guides inherit its changes and its interface translation without repeating them.

**Styles and script are files.** The landing's CSS and JavaScript are `web/assets/site.css` and
`web/assets/site.js`, and the guides' own CSS is `web/assets/guide.css` (generated from `GUIDE_CSS` in
`guides.py`); the pages link them, so the browser keeps one copy of them for the whole site.
`build.py` puts `?v=<hash>` on those URLs, so a change reaches visitors at once. What changes with the language
(the "LATEST" badge, the date locale, the "could not load the list" notice) travels in `data-` attributes on the
script tag, translated through `strings.json` like any other text. The content-security policy therefore needs
no script hashes (`script-src 'self'`, nothing else), and generation fails if a page carries inline code.

**The simulation of the app.** The window at the top of the landing is not a picture: it is a small copy of the app
that works (`web/assets/demo/demo.js` and `demo.css`), with invented servers and nothing real behind it. The page
arrives with the screenshot, which is also what search engines and people without JavaScript see, and `site.js`
loads the copy once the page has finished loading and the browser is idle (on a phone, only when it is asked for),
so it does not slow the page down. Its texts are the app's
own: `python web/_tools/demo_assets.py` takes them from `Strings*.resx`, the release notes and the store's
summaries and writes `data.<language>.js`. What the app does not have (the names of the servers, the chat) is in
`web/_i18n/demo.json`, in the five languages. **Run it, and then `build.py`, at every release**, and also when a
screen that the copy shows changes: otherwise the website keeps showing the previous version. A change in how a
screen looks has to be made in `demo.js` by hand.

**The rest of the scenery.** Each scene of the landing is text first: the inventories, the ground you can mine and
the torch are decoration that `site.js` adds, hidden from screen readers. With "reduce motion" on nothing moves and
everything is in place from the start.

**Counter and headers.** GoatCounter's `count.js` (ISC licence, 9 KB) is copied into `web/assets/count.js` and
served from the site itself: a script from another domain without an `integrity` attribute runs with the whole
page in reach and its owner can change it whenever they like, and with `integrity` every update of theirs would
have broken the counter without a word. To update it, download `https://gc.zgo.at/count.js` again, replace the
file and run `build.py` (which puts its `?v=` on it). `web/vercel.json` gives Vercel the security headers
(`X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`, `X-Frame-Options` and `frame-ancestors`, which
does not work in a `<meta>` tag) and caches for a year only what carries `?v=` in its address; the images and the
news feed keep their address when they change and are not marked immutable. GitHub Pages ignores that file and
the copy made by the "Assemble site" step does not carry it. Each language has its own manifest
(`web/assets/site.<language>.webmanifest`, generated by `build.py` from the Spanish one, with its description in
`strings.json` and its own start page).

**The 404 page.** `web/404.html` is what Vercel and GitHub Pages serve, with a real 404 status, for any address that
does not exist at any depth, so every path in it is absolute from the root (a relative one would resolve against the
address that failed). It carries the five languages in one file; `web/assets/404.js` picks one from the address
prefix (`/en/`, `/de/`, ...) and falls back to Spanish, and the page counts nothing (no GoatCounter). `build.py`
gives it its own content-security policy and the `?v=` hashes. GitHub Pages serves the project under
`/MC-ServerLauncher/`, so the "Assemble site" step of `.github/workflows/docs.yml` prefixes every root-absolute
`href`/`src` in its copy of the file. The artwork (`web/assets/404/hero.webp`) is AI-generated in Minecraft's look;
the stone "404" (`code.webp`) is rendered from the game's stone texture by `web/_tools/make_404_art.py`.

**What is checked while generating.** Generation fails, writing nothing, if a language is missing a string,
if its structure differs from the Spanish one, if a long text is identical to the Spanish (untranslated), if
a `title` is over 78 characters or a `description` is outside 70–175, or if an internal `{guide:id}` link
does not exist. It also rewrites the guides' entries in `sitemap.xml` (between the `guides:start` and
`guides:end` markers) and the cards of the landing's "Guides" section. For the landing it also fails when a text that
is seen or read aloud (`alt`, `aria-label`...) is the same as in Spanish: a new sentence cannot be published
untranslated. Proper names and figures that really are the same go in `SAME_TEXT` in `build.py`. A short key in
`strings.json` carries its surroundings (`>Guías<`) so that it does not match inside another sentence.

**What people searched for (October 22, 2026).** Search Console, last 28 days: 12 clicks, 177 impressions
and an average position of 16.8. The queries with clicks are brand ones (`mc server launcher`, `server
launcher`); long-tail queries already appear but without clicks yet (`minecraft server mods download`,
`minecraft server descargar`, `how to add mods to minecraft server`). As a result:

- `mods`: the H1 carries "how to add mods to a Minecraft server", there is a "Where to download Minecraft server
  mods" section and a "How do I add mods...?" FAQ entry. The URL is unchanged so what is already indexed is not
  lost. Since 2026-12-30 the title says "how to make a Minecraft server with mods" instead: on Bing the Spanish
  guide was shown around position 7 with a CTR of 0.74%, for searches that ask how to create the server.
- `descargar`: new, for "minecraft server descargar" and "download minecraft server jar".
- `comparativa`: new, for "best Minecraft server manager / launcher for Windows". Every fact in the table
  comes from each project's official website, read on October 22, 2026 (Crafty Controller, Pterodactyl, AMP
  and MCSManager). What could not be checked is not claimed: for AMP it only says it is paid and that prices
  are on its website. When updating it, re-read their sites and change the date in the text.
- The three older guides carry "MC Server Launcher" (the name the app window shows) in the description, and
  link to `descargar` and `comparativa` from their last section.

**Brazilian Portuguese.** The `/pt/` version is written in Brazilian Portuguese (`pt-BR`: "você", "hospedar",
"baixar"), because the Portuguese-language searches seen in Bing and GoatCounter come from Brazil ("criar
servidor de minecraft"). The URL stays `/pt/` and the internal key stays `pt`; what changes is the tag:
`hreflang="pt-BR"` (landing, guides and `sitemap.xml`), `<html lang="pt-BR">`, `og:locale` `pt_BR` and `inLanguage`
in the structured data. That mapping lives in `HREFLANG` in `guides.py`. The button names between quotes are the
app's own, and the app is still in European Portuguese.

**Adding a guide.** Create `web/_i18n/guides/<id>.json` by copying an existing one (slugs, dates, `icon`, `order`, the
`need` it solves and the five languages), add it in Spanish to the three places of `web/index.html` that list the
guides (the menu, the `#guias` section and the footer), with `card_title` / `card_desc` as text and
the Spanish slug's path as link, and run `python web/_i18n/build.py`. The page that gathers the guides updates itself.
`ping-indexnow.py` picks it up by itself. The available blocks are `h2`, `p`, `ul`, `tip`, `steps` and `table`
(four columns at most; it stacks on mobile). With `"howto": false` the guide generates no `HowTo`; otherwise it
uses its last `steps` block. Change `modified` only when you really edit it: the sitemap shows it.
The date of the five landing pages takes care of itself: `build.py` keeps a hash of each one's text in
`web/_i18n/landing.json` and, when the text changes, writes today's date there and in `web/sitemap.xml`. It also
takes `softwareVersion`, in the structured data, from the newest version in `web/_i18n/releases.json`.

**After publishing.** In Search Console, *URL Inspection → Request indexing* with the five Spanish
addresses (it finds the rest through the sitemap and `hreflang`), and `python web/_i18n/ping-indexnow.py` for
Bing, **once deployed** (`--dry-run` only lists the addresses, sending nothing). Wait a few weeks and look under *Performance* at which queries bring impressions to each guide; in
GoatCounter, which guide ends in a download click.

## When a number does not add up

- GoatCounter usually shows fewer visits than other tools because it ignores bots and cannot see people
  who block third-party scripts; that is expected from privacy-respecting measurement.
- Download counters include the ones you make yourself when testing a release.
