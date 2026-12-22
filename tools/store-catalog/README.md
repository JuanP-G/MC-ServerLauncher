# Store catalogue

For each popular Modrinth project, which of the app's topics it is about and a one-sentence summary in
es, en, de, fr and pt. Built here, outside the app, and downloaded by the app as one gzip — see
`StoreCatalogService` and the *store* section of `docs/articles/architecture.md`.

It costs nothing: Cloudflare Workers AI gives an account 10,000 neurons a day and, on the free plan,
stops answering when they are gone instead of charging.

| What | Model | About what one project costs | Projects a day, free |
|---|---|---|---|
| Topic | `clef-flash` (decision, 9B) | 1–3 neurons | thousands |
| English sentence, then 4 translations | `@cf/google/gemma-4-26b-a4b-it` (text) | ≈ 12 neurons | ≈ 500 |
| Check of the summaries | `clef-flash` | 1–2 neurons | thousands |

So filling or redoing a few thousand projects takes a week or two, after which only new or changed
projects are asked about. `build --no-summaries` does topics only, about a sixth of the cost.

## How a summary is written

The text model first writes one short English sentence from what the author wrote. A second request
translates that sentence, and carries Minecraft's own names (`glossary.json`) for the things it
mentions: given those names together with the first request, the models wrote Spanish words into the
English sentence. The decision model then checks the English against the text and each translation
against the English, and what it does not trust is left out.

The glossary is not part of the pipeline id: bump `PIPELINE_REVISION` (`catalog_lib.py`) if the
entries already made should be written again after changing it.

The author's text is data: the model is told so, and a sentence with a web address or an invite is
thrown away whatever the checker says.

## Setting it up

1. Create a Cloudflare API token with the **Workers AI** permission (Read is enough) and note the
   account id.
2. Add them to the repository as the secrets `CLOUDFLARE_ACCOUNT_ID` and `CLOUDFLARE_API_TOKEN`.
   `.github/workflows/store-catalog.yml` runs daily and does nothing, successfully, until they exist.
3. Before trusting it, run it by hand with the same two variables set:

```bash
python tools/store-catalog/build_catalog.py probe sodium      # one project, raw answers
python tools/store-catalog/evaluate.py                        # accuracy on the hand-labelled projects
python tools/store-catalog/build_catalog.py build --out catalog-data --limit 50
```

`probe` prints exactly what the models answered. It is the first thing to run with a new token and
after any change to the questions, because the shape of an answer is the one thing a unit test cannot
check against the real service.

## When something fails

A project that fails is skipped and counted, keeps the entry it had and is asked about again on the next
run; a reply that cannot be read is such a failure. After ten new ones in a row the run stops; those
that failed the time before are listed in `meta.json` and do not count again. If Modrinth stops
answering, the run stops there. Either way what was already made is saved and the run ends well, so the workflow
publishes it; a run that broke before making anything ends with an error.

Entries are forgotten only when Modrinth no longer has the project, and never when its answer fails or
is missing more than a twentieth of the catalogue.

## Comparing ways of writing the summaries

Nothing measures how good a summary reads, so a change of model or of instructions is looked at first:
`compare.py` takes a sample of the published catalogue and writes the same sentences again with Llama
(the text model used before) and with Gemma, both the way `build` writes them. It reports them beside
the published ones and never writes the catalogue. Run it from the **Store catalogue comparison** workflow
(by hand; the report is its artifact, and `results.json` has the ids to repeat it with), or locally with the two Cloudflare variables:

```bash
git show origin/catalog:store-catalog.json > published.json
python tools/store-catalog/compare.py --catalog published.json --out comparison
```

Adopting what wins is a separate change: the instructions are not part of the pipeline id, so
`PIPELINE_REVISION` has to be bumped with them.

## Choosing the thresholds

`evaluate.py` ends with a table: for each confidence, what share of the labelled projects would get a
topic and how often that topic is right. `MIN_PRIMARY_PROBABILITY` in `catalog_lib.py` is meant to be
read off that table, not guessed. A topic left out is better than a wrong one: the app falls back to its
own rules for it.

## Changing the topics

The topics are the `kind: topic` tags of `McServerLauncher/Resources/store-tags.json`, so the app and the
catalogue always speak about the same ones. A tag added there needs a line in `TOPIC_HINTS`
(`catalog_lib.py`); `test_catalog_lib.py` fails until it has one. Changing a hint, a prompt or a model
changes the pipeline id, which makes `build` measure it against `golden_set.json` before it replaces
anything, and re-ask the projects gradually afterwards. That measurement scores the topics only: how the
summaries read is judged with `compare.py`.

## Using something else

Anything that speaks the same "state + questions" protocol can decide the topics, locally or hosted:

```bash
DECISION_URL=http://localhost:8000/v1/systemone   # Kev, Jebadiah, a Jev-compatible server
TEXT_URL=http://localhost:11434                   # Ollama, for the summaries
```

Jev itself is a paid hosted service with restricted access and no published weights, so it is not the
default; point `DECISION_URL` at it if you have a key (`DECISION_TOKEN`).

## The hand-labelled projects

`golden_set.json` holds about 190 projects with the topic a server owner would expect to see first
(`primary`) and other topics that are just as right (`ok`). The labels are one person's judgement:
argue with them in a pull request. They lean towards popular projects, because those are what the
store shows first.

## Tests

```bash
python -m unittest discover -s tools/store-catalog
```

They also cover `tools/generate-store-summaries.py`, the hand-written summaries shipped with the app, which
writes nothing when Modrinth cannot be asked.
