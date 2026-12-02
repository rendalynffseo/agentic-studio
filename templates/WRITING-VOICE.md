# Writing voice: homepage articles and blog posts that read like a person wrote them

Applies when the brief has `"writing_voice": "human"` (the default for new websites). Content, blog-writing and development agents follow it. QA proves it with the voice check, and the queue re-runs that check before QA can pass.

## Length

- The homepage article (main content, excluding navigation and the footer) targets `homepage_word_target` words. The default is 4,500.
- The accepted range is the target ± 500 words, always within 2,000–5,000. For example, a 4,500 target accepts 4,000–5,000 words.
- Reach the length with substance: real explanations, worked examples, comparisons, local specifics, step-by-step help and answers to follow-up questions. Never pad or repeat yourself.
- If supplied copy or pinned blocks make the range impossible, report the conflict instead of padding.

## Sound like a knowledgeable person talking to one reader

- **Write to "you."** Picture one real visitor from the brief's audience and target country, and answer what they would ask.
- **Be specific.** Use real names, numbers, places, steps, prices and examples that are supplied or verified. A specific detail beats any adjective. Never invent facts, statistics, reviews or experiences.
- **Vary the rhythm.** Mix short sentences with longer ones. Some paragraphs are one line; some are five. A few fragments are fine.
- **Vary the shape.** Sections should differ: one a short direct answer, another a numbered how-to, another a comparison table or a quick example. Don't give every section the same intro, three paragraphs and a recap.
- **Have a point of view.** Say what usually works, what to avoid, and who something is *not* for. Hedge only where the facts are uncertain.
- **Use the audience's own words.** Match the language and everyday terms people in the target market actually use. For a Philippine audience, local references, places, payment methods and natural Taglish are welcome where the brief's language allows.
- **Start fast and end usefully.** Open with the answer or the hook, not with "In today's…". End with a next step, a practical tip or the CTA, never a recap or a "Conclusion" section.
- **Use plain punctuation.** Use periods and commas. Keep em dashes rare (at most about one per 250 words).

## Never use these (the voice check fails on them)

"In today's fast-paced/digital world", "ever-evolving landscape", delve, tapestry, "look no further", "embark on a journey", "unlock the potential/power", "harness the power", "a testament to", "navigate the complexities", "whether you're a seasoned…", game-changer, "take it to the next level", unleash, "in the realm of", "it's important/worth noting", "rest assured", "buckle up", "without further ado", "let's dive in", "deep dive", "in conclusion/in summary/to sum up/all in all", "beacon of", "symphony of", nestled, "a plethora/myriad of". Also no heading such as Conclusion, Final thoughts, Wrapping up, Summary or Key takeaways.

## Use sparingly (the check fails if they pile up)

Seamless, robust, leverage, utilize, cutting-edge, state-of-the-art, furthermore, moreover, additionally, crucial, pivotal, elevate, empower, foster, streamline, landscape, journey, comprehensive, unparalleled, top-notch, hassle-free, world-class, peace of mind, ultimately, "it's not just / more than just", "in essence", "when it comes to", boasts. The limit is about one per 700 words in total, and no single one more than 3 times.

## The voice check

```powershell
node lib/voice-check.mjs --text <draft.md>                      # writers: check a draft before handing it off
node lib/voice-check.mjs --dir <built site> --job jobs/<job>     # QA: homepage + every blog post, saves artifacts/voice-check.json/.md
```

It fails when it finds:
- a banned phrase or recap heading
- too much filler, or one filler word repeated
- too many em dashes
- monotone sentences (all about the same length)
- many sentences starting the same way
- a homepage outside its word range

It also warns about identical section shapes, formula headings and repeated "X, Y and Z" lists. Every finding quotes the line to rewrite. Rewrite those lines in your own words; don't just swap synonyms.

For tasks that keep existing pages (blog updates, affiliate updates, redesigns), only pages the task adds or changes are judged. Untouched older pages are listed as information and never block the task.

The check catches the patterns readers notice. It cannot prove who wrote a text, and passing it is not a claim about any AI detector or about rankings.
