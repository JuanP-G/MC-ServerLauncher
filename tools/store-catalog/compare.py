#!/usr/bin/env python3
"""Writes the same summaries three ways, so that a person can choose.

    python tools/store-catalog/compare.py --catalog published.json --out comparison

* published: the sentences the app shows today, read from the published catalogue. Costs nothing.
* llama:     the text model used before, writing the same way as gemma.
* gemma:     the model the catalogue uses, writing the way `build` does: a short English sentence first and
             then, in a second request, its translations with Minecraft's own names.

Both new ones go through the same verifier as the catalogue. It writes report.md (the three side by
side), summary.md (the counts) and results.json (the ids and every sentence) to --out. --ids repeats
the same projects, so that two runs can be compared. The catalogue is only read, never written.

It spends the account's allowance, at least 1,200 neurons for 50 projects: see catalog_lib.py for the
environment variables. In GitHub it is the "Store catalogue comparison" workflow, run by hand.
"""

import argparse
import json
import os
import random
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import catalog_lib as lib  # noqa: E402

ARMS = {"llama": lib.LLAMA, "gemma": lib.GEMMA}
# What has been written for "sign" and is not the game's word.
_WRONG_SIGN = re.compile(r"(?<!\w)(cartels|señal|señales|signo|signos)(?!\w)", re.IGNORECASE)
_OPENING = re.compile(r"^(this|the)\b[^.]{0,60}?\b(mod|plugin)\b", re.IGNORECASE)


def uses(forms, text, lang):
    """Whether a translation has the game's name, singular or plural, as whole words."""
    if lang == "de":    # it declines and makes compounds, so the name may be part of a longer word
        return any(form.lower() in text.lower() for form in forms)
    return any(re.search(rf"(?<!\w){re.escape(form)}(?!\w)", text, re.IGNORECASE) for form in forms)


# "vanilla" turned into the flavour.
_FLAVOUR = {"es": "vainilla", "de": "vanille", "fr": "vanille", "pt": "baunilha"}


def foreign_in(english, glossary):
    """The game names of another language that slipped into an English sentence."""
    return [form for term, languages in glossary.items() for forms in languages.values()
            for form in sorted(set(forms))
            if form.lower() not in (term, term + "s")       # "Spawner" is German and English alike
            and re.search(rf"(?<!\w){re.escape(form)}(?!\w)", english, re.IGNORECASE)]


def sample(entries, glossary, count, seed=1):
    """Ids to compare, the same for the same catalogue: the cases known to go wrong (a game term in
    the sentence, a translation that was dropped) and as many taken at random."""
    ids = sorted(pid for pid, entry in entries.items() if "s" in entry)
    random.Random(seed).shuffle(ids)
    chosen = []

    def take(wanted, how_many):
        for pid in ids:
            if how_many <= 0 or len(chosen) >= count:
                return
            if pid not in chosen and wanted(entries[pid]["s"]):
                chosen.append(pid)
                how_many -= 1

    take(lambda s: "sign" in lib.terms_in(s.get("en"), glossary), count // 6)
    take(lambda s: bool(lib.terms_in(s.get("en"), glossary)), count // 6)
    take(lambda s: len(s) < len(lib.LANGS), count // 5)
    take(lambda s: True, count)
    return chosen


def refused(rows, arm, why):
    """How many translations were thrown away for one reason; unknown for what is already published."""
    if arm == "published":
        return "-"
    return sum(1 for row in rows for lang, (reason, _) in row["dropped"].get(arm, {}).items()
               if reason == why and lang != "en")


def counts(rows, arm, glossary):
    """What can be counted about one way of writing, over the projects it wrote something for."""
    texts = [row["arms"][arm] for row in rows if arm in row["arms"]]
    kept = [t for t in texts if t.get("en")]
    named = used = 0
    for text in kept:
        for term in lib.terms_in(text["en"], glossary):
            for lang in lib.OTHERS:
                if lang in text:
                    named += 1
                    used += uses(glossary[term][lang], text[lang], lang)
    return {
        "asked": len(texts),
        "with a summary": len(kept),
        **{f"kept {lang}": sum(1 for t in kept if lang in t) for lang in lib.OTHERS},
        "refused by the checker": refused(rows, arm, "checker"),
        "refused as too long or with '!'": refused(rows, arm, "format"),
        "opens with 'This/The … mod'": sum(1 for t in kept if _OPENING.match(t["en"])),
        f"English over {lib.TARGET_CHARS} characters": sum(1 for t in kept if len(t["en"]) > lib.TARGET_CHARS),
        "English over 170 characters": sum(1 for t in kept if len(t["en"]) > lib.MAX_SUMMARY_CHARS),
        "game names used": f"{used} of {named}",
        "English with another language's names": sum(1 for t in kept if foreign_in(t["en"], glossary)),
        "'vanilla' translated as the flavour": sum(
            1 for t in kept for lang, word in _FLAVOUR.items() if word in t.get(lang, "").lower()),
        "wrong Spanish for 'sign'": sum(
            len(_WRONG_SIGN.findall(t.get("es", ""))) for t in kept if "sign" in lib.terms_in(t["en"], glossary)),
    }


def render(rows, glossary, spent, failures, stopped):
    arms = ["published", *ARMS]
    table = {arm: counts(rows, arm, glossary) for arm in arms}
    lines = [f"# Summaries compared over {len(rows)} projects", ""]
    if stopped:
        lines += [f"**Stopped early:** {stopped}.", ""]
    lines += ["| | " + " | ".join(arms) + " |", "|---" * (len(arms) + 1) + "|"]
    for name in table["published"]:
        lines.append(f"| {name} | " + " | ".join(str(table[arm][name]) for arm in arms) + " |")
    lines.append("| failed requests | " + " | ".join(str(failures.get(arm, 0)) for arm in arms) + " |")
    lines.append("| neurons spent | " + " | ".join(f"{spent.get(arm, 0):.0f}" for arm in arms) + " |")
    summary = "\n".join(lines) + "\n"

    for row in rows:
        lines += ["", f"## {row['name']}", "", f"> {row['description']}", ""]
        for lang in lib.LANGS:
            lines.append(f"**{lang}**")
            for arm in arms:
                text = row["arms"].get(arm)
                why, refused_text = row["dropped"].get(arm, {}).get(lang, (None, None))
                gone = f"(dropped, {why}) {refused_text}" if why else "(dropped)"
                shown = "(not asked)" if text is None else text.get(lang, gone)
                lines.append(f"- {arm}: {shown}")
            lines.append("")
    return summary, "\n".join(lines) + "\n"


def compare(entries, projects, ids, arms, glossary):
    """Runs every arm over every project. Returns (rows, failures per arm, why it stopped)."""
    rows, failures, stopped = [], {}, None
    for pid in ids:
        project = projects.get(pid)
        if project is None:
            continue
        facts = lib.describe(project, lib.project_kind(project))
        row = {"name": facts["name"], "description": " ".join(facts["one_line_description"].split()),
               "id": pid, "arms": {"published": entries[pid].get("s", {})}, "dropped": {}}
        for arm, models in arms.items():
            if not models.neurons.has_room(60):
                stopped = f"the budget of '{arm}' is spent"
                break
            try:
                row["arms"][arm], _, row["dropped"][arm] = lib.draft_summaries(models, facts, glossary=glossary)
            except Exception as err:    # one reply must not cost the whole comparison
                if isinstance(err, lib.ApiError) and err.out_of_budget:
                    stopped = "the account's free allowance is spent"
                    break
                failures[arm] = failures.get(arm, 0) + 1
                print(f"  ! {arm}, {project.get('slug', pid)}: {type(err).__name__}: {err}", file=sys.stderr)
        if stopped:
            break       # a project only some arms wrote would tilt the counts
        rows.append(row)
    return rows, failures, stopped


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--catalog", required=True, help="the published store-catalog.json (only read)")
    parser.add_argument("--out", default="comparison")
    parser.add_argument("--count", type=int, default=50)
    parser.add_argument("--budget", type=float, default=2000, help="neurons each new way may spend")
    parser.add_argument("--ids", default="", help="these projects, comma separated, instead of a sample")
    args = parser.parse_args(argv)

    models = {arm: lib.Models(model, args.budget) for arm, model in ARMS.items()}
    if not all(m.account and m.token for m in models.values()):
        print("Set CLOUDFLARE_ACCOUNT_ID and CLOUDFLARE_API_TOKEN first.")
        return 1

    with open(args.catalog, encoding="utf-8") as handle:
        entries = json.load(handle)["projects"]
    glossary = lib.load_glossary()
    asked = [pid.strip() for pid in args.ids.split(",") if pid.strip()]
    ids = [pid for pid in asked if pid in entries] if asked else sample(entries, glossary, args.count)
    rows, failures, stopped = compare(entries, lib.fetch_projects(ids), ids, models, glossary)

    summary, report = render(rows, glossary, {a: m.neurons.spent for a, m in models.items()}, failures, stopped)
    os.makedirs(args.out, exist_ok=True)
    results = json.dumps({"ids": ids, "rows": rows}, ensure_ascii=False, indent=1)
    for name, text in (("summary.md", summary), ("report.md", report), ("results.json", results)):
        with open(os.path.join(args.out, name), "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)
    print(summary)
    return 0 if rows else 1


if __name__ == "__main__":
    sys.exit(main())
