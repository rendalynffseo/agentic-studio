# Structured data (schema) standard

Every website gets JSON-LD structured data that matches what visitors can see on the page. Development adds it. Technical SEO checks it with `node lib/seo-agent.mjs audit`. The owner can add more in **Edit website → SEO tools**: **Author & byline** and **Products, apps & reviews**.

## Always

| Page | Schema |
|---|---|
| Homepage | `Organization` (name, url, logo when one exists) and `WebSite` (name, url) |
| Every page with breadcrumbs | `BreadcrumbList` that matches the visible breadcrumbs |
| Blog posts | `BlogPosting`: headline, description, image, datePublished, dateModified, url, `author` |
| Other content pages | `WebPage` (or `Article` for long guides), with `author` when the brief has authors |
| Visible FAQ section | `FAQPage` with the same questions and answers |

## Authorship (brief `authors`)

- The brief lists the site's authors: `{"name", "job_title", "url", "bio"}`. The first author is the default.
- Posts and guide pages show a visible byline under the main heading, such as "By Ana Cruz, Mobile games editor · Updated Dec 1, 2026". The same author appears in the schema as `author: {"@type": "Person", name, jobTitle, url}`.
- If the brief has a profile link, link the byline to it. If it does not, and the site has an About page, link to that.
- Never invent authors, credentials, experience or bios. If the brief has no authors, use the organization as `author` and do not show a personal byline.

## Products, apps and reviews (brief `products`)

Add these only from data the owner supplied in the brief's `products`, or through the editor tool:
- `Product` for things people can buy: name, image, brand, description, and `offers` with price, priceCurrency, availability and url. This makes the page eligible for Product snippets and Merchant listings.
- `SoftwareApplication` for apps: name, operatingSystem, applicationCategory, and `offers` (price `0` for free apps).
- `Review` for the site's own editorial review: reviewRating (1–5), the author (a real person from `authors`), reviewBody, and optional positiveNotes and negativeNotes for pros and cons. This makes the page eligible for Review snippets.
- Price, availability, rating and review text must also be visible on the page, for example as a product card.

## Never

- Never invent prices, availability, ratings, reviews or review counts.
- Never add `AggregateRating` unless the site really collects ratings from users and shows them. The audit warns about any `AggregateRating`.
- Never mark up content that is hidden or that does not appear on the page.
- Never add self-serving reviews of the site owner's own business or organization (`LocalBusiness`/`Organization` reviews).
- Never claim that schema guarantees rich results. Google decides whether to show them.
