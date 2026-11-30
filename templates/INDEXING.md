# Indexing playbook: getting sites and blog posts into search results

Search engines index what they can **discover**, **fetch**, and **trust as canonical**. Each stage removes one reason a page would stay out of the SERP. Tool: `node lib/seo-agent.mjs` (no dependencies). Every command can save JSON and Markdown evidence into the job with `--job <job>`.

## What happens automatically for every new website

Once a website job finishes and deployment to the production domain is authorized:

1. Development builds the site for discovery.
2. Technical SEO must pass the indexability audit before the queue moves on.
3. The desktop runtime checks the live site and submits every crawlable URL.
   - **IndexNow** (Bing, Yandex, Naver, Seznam, Yep) needs no account.
   - **Google** submission needs this user's one-time Google connection (below).
4. Measurement later reports Google's real index status.

Users do not type commands for any of this. Indexing is **requested** automatically. Whether a page is indexed, and where it ranks, is decided by the search engine, based on content usefulness, competition, links and site reputation. The workflow never claims indexing or rankings without Search Console data.

## The Search engines window (every website)

Select a website, then **Google & search engines** (under Website tools). The window shows a plain-language checklist, and every yellow or red item comes with a "How to fix" line:

| Item | Meaning |
|---|---|
| Search engines can open your pages | Live pages that return 200, are not noindex, have a correct canonical and no sign-in wall |
| Sitemap and robots.txt | Found on the live site |
| Instant indexing (IndexNow) | This site's key file is live, so Bing, Yandex, Naver, Seznam and Yep are notified instantly |
| Google Search Console | Google is connected and this site is shared with it |
| Last submission | What was sent and accepted |
| Google has your sitemap | Whether Google has actually read the sitemap yet (⏳ = sent, not read yet; nothing to fix) |
| Old sitemaps in Search Console | Sitemaps still listed in Search Console that no longer exist on the site |
| Pages on Google | Google's real status for each page (URL Inspection): how many are on Google and which are not yet |

**Automatic discovery boosters (every live publish, no action needed):**
- The homepage links to the newest posts. If it doesn't already, Agentic adds a small managed "Latest articles" list. Google re-crawls an indexed homepage often and follows these links.
- `feed.xml` (Atom) lists the newest posts. It is submitted to Search Console as a second sitemap, and Google's WebSub hub is pinged so the new posts are fetched promptly.
- The sitemap is resubmitted with fresh `<lastmod>` dates, and IndexNow notifies Bing, Yandex, Naver, Seznam and Yep instantly.

Apps cannot press Search Console's "Request indexing" for normal pages. Google offers no API for it, and the Indexing API is only for job postings and livestreams. These boosters are the supported ways to get new pages found fast.

"Submitted" only means Google was asked. Google first reads the sitemap (hours to days), then crawls and decides whether to index each page (days to weeks). Before every live publish, Agentic adds `<lastmod>` dates to the sitemap (`node lib/seo-agent.mjs sitemap-dates --dir <site>`), so search engines can see which pages changed.

Buttons:
- **Check again**: re-runs the checklist.
- **Submit now**: sends the crawlable pages after you confirm.
- **Save IndexNow file**: for sites published outside Agentic. Save the file into the site's main folder or `public/`, then republish.
- **Google sign-in**: opens Setup, where you sign in with Google once.
- **Open report**: opens the live check report.

**IndexNow needs no account.** Each user gets a stable key for each site, created from a private secret in their profile (`%APPDATA%\agenticPower\indexnow-secret`). The key file `<key>.txt` is added automatically before every **Deploy to Vercel → Production**, so it survives rebuilds.

## Connect Google (once per user)

In Agentic Studio, go to **Setup → Search engine indexing → Sign in with Google**. Your browser opens. Choose the Google account you use for your websites and select **Allow**. That's all.

- Sites already in that account's Search Console are found automatically.
- **New sites are added for you.** Before a production publish, Agentic adds Google's small verification file. After the publish, it verifies the site, adds it to your Search Console and submits the sitemap. You don't need to visit Search Console.
- The sign-in is stored only in your Windows profile (`%APPDATA%\agenticPower\google-account.json`). **Sign out of Google** removes it and revokes access.

**Advanced (agencies and automation):** under **Setup → Search engine indexing → Advanced**, you can connect a Google Cloud service-account key instead. Add the service account's email as an Owner of each site in Search Console. The CLI equivalent is `node lib/seo-agent.mjs setup --key-file <file>`.

## Publisher setup: enable "Sign in with Google" (once, by whoever ships the app)

Users never do this. The app's publisher registers one Google client and ships its ID with the app.

1. At https://console.cloud.google.com, create (or choose) a project for Agentic Studio.
2. Go to **APIs & Services → Library** and enable **Google Search Console API** and **Site Verification API**.
3. Go to **APIs & Services → OAuth consent screen** (Google Auth Platform):
   1. Choose **External**.
   2. Enter the app name and a support email.
   3. Add the scopes `.../auth/webmasters` and `.../auth/siteverification`.
4. Go to **Credentials → Create credentials → OAuth client ID → Application type: Desktop app**. Copy the client ID and client secret into `config/google-oauth.json`. For a desktop client, Google treats the secret as non-confidential.
5. While the consent screen is in **Testing**, only test users you add can sign in (up to 100). To let anyone sign in, select **Publish app**.
   - Until Google verifies the app, users see an "unverified app" warning and the number of users is capped.
   - To remove the warning, submit the app for Google verification, which requires a privacy policy URL.
6. Rebuild and release the app.

Google credentials are read from the signed-in account, or from a service-account key. As an advanced option, they can also come from the `GSC_SERVICE_ACCOUNT_FILE` environment variable. Never copy tokens or keys into jobs, briefs, artifacts or sites.

## Brief fields

| Field | Meaning |
|---|---|
| `domain` | Production origin, e.g. `https://example.com`. Canonicals, sitemap and robots must use it. |
| `deployment_authorized` | Required before any submission. A site that is not published must not be submitted. |
| `indexing_submission` | `after_production_deploy` (default) submits once a production deploy passes the live check. `off` disables submission. |
| `search_console_property` | Optional. Leave this empty to detect the property automatically from the connected account. Set it, for example `sc-domain:example.com`, only to force a specific property. |
| `search_console_available` | The owner has Search Console access, which may be manual. |


## 1. Build for discovery (content, architecture, blog writing, development)

- Every indexable page has a unique `<title>` (≤ 60–65 chars), a meta description, exactly one `<h1>`, `<html lang>`, and an **absolute self-referencing canonical** on the production origin.
- **No orphans.** Every page and post is linked from at least one other page with a plain `<a href>`: the blog index links every post, each post links 2–4 related posts and its parent page, and the homepage links the blog index and the newest posts.
- `sitemap.xml` lists every indexable page, and only those, with `<lastmod>` taken from the real content update date. `robots.txt` allows crawling and declares `Sitemap: https://<domain>/sitemap.xml`.
- Blog posts: substantial unique main content (no thin or near-duplicate pages), a visible publish date, and `BlogPosting`/`Article` JSON-LD whose fields match visible facts. Add `BreadcrumbList` where breadcrumbs are shown.
- Serve real HTML. Important content and links must not depend on client-side JavaScript to appear.

## 2. Audit the build (technical-seo-agent: required)

```powershell
node lib/seo-agent.mjs audit --dir <project>/dist --origin https://<domain> --job jobs/<job>
```

This saves `artifacts/seo-audit.json` and `.md`. The queue rejects stage 08 unless the audit `passed`. Fix every error:
- missing or off-origin canonicals
- broken internal links
- orphan pages
- sitemap omits or wrongly includes pages
- robots blocking
- invalid JSON-LD

Review the warnings and fix or accept each one with a reason. If the reviewed release is intentionally preview-only, for example because the signup destination is still missing, run `--mode preview` instead. That mode proves nothing is indexable. Also set a non-empty `indexing_blocker` in the stage handoff that names what must change before production.

If the site's build writes sitemaps without `lastmod`, fix the site's build script. As a stopgap, `sitemap --dir <out> --origin <url> --write` regenerates the sitemap from the indexable pages and adds the robots Sitemap line.

## 3. Release (release-agent)

For a production deploy, generate an IndexNow key file in the output **before** deploying:

```powershell
node lib/seo-agent.mjs indexnow-key --job jobs/<job> --dir <project>/dist
```

Then deploy. Remove deployment protection or sign-in walls for public production sites. A 401 or login page can never be indexed.

## 4. Verify live and submit (indexing-agent)

```powershell
node lib/seo-agent.mjs live-check --origin https://<domain> --job jobs/<job>
node lib/seo-agent.mjs submit --origin https://<domain> --job jobs/<job> --dir <project>/dist            # dry run
node lib/seo-agent.mjs submit --origin https://<domain> --job jobs/<job> --dir <project>/dist --confirm  # send
```

- `live-check` fetches robots.txt and the live sitemap, then fetches every URL in it. It flags:
  - non-200 responses
  - redirects
  - `X-Robots-Tag` or meta noindex
  - wrong canonicals
  - robots blocks
  - sign-in walls
- `submit` only sends URLs that passed the live check. It sends them to **IndexNow** (Bing, Yandex, Seznam, Naver, Yep), which needs the deployed key file. It also submits the sitemap to **Google Search Console** when a property and credentials are configured. Google does not support IndexNow, and its sitemap ping endpoint is retired. The Google Indexing API is only for job postings and livestreams, so do not use it for normal pages.
- Without Google credentials, record the manual steps for the owner:
  1. Verify the property in Search Console.
  2. Submit `sitemap.xml` under Sitemaps.
  3. Use URL Inspection → Request indexing for the homepage and the newest posts. This has a daily quota.

Save `artifacts/indexing-report.json`:

```json
{
  "status": "submitted | ready_pending_deployment | blocked",
  "origin": "https://example.com",
  "live_check_evidence": "artifacts/indexing-live-check.json",
  "submission_evidence": "artifacts/indexing-submission.json",
  "manual_actions": ["Verify sc-domain:example.com in Search Console", "..."],
  "recheck_date": "YYYY-MM-DD",
  "notes": "Why this status; what blocks indexing, if anything"
}
```

`submitted` requires a non-dry-run submission evidence file in which at least one engine accepted the request. `ready_pending_deployment` is for builds that are not deployed or authorized. `blocked` names the live blocker, for example a 401 sign-in wall, noindex or an unconnected domain.

## 5. Measure real coverage (measurement-agent)

After 3–14 days, run:

```powershell
node lib/seo-agent.mjs inspect --origin https://<domain> --job jobs/<job> --limit 50
```

This saves `artifacts/index-coverage.json` with Google's verdict, coverage state, last crawl and chosen canonical for each URL. Diagnose the pages that are not indexed:
- **Discovered – currently not indexed**: needs stronger internal links and more distinct content.
- **Crawled – currently not indexed**: needs quality and uniqueness improvements.
- **Duplicate, Google chose different canonical**: consolidate or differentiate the page.

Turn each diagnosis into the next improvement job. Record only observed results, and never claim indexing or rankings without this evidence.

## Rules

- Submission is an external action. Run it only for the brief's own origin, after an authorized deploy, and never for preview URLs.
- Submitting asks search engines to crawl. It does not guarantee indexing or rankings. Quality, uniqueness and links decide whether a page stays indexed.
- New blog posts on an already-live site: re-run audit, deploy, `live-check`, then `submit --confirm`. IndexNow accepts the updated URLs immediately.
