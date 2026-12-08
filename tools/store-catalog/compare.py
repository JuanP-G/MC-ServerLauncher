#!/usr/bin/env python3
"""Writes the same summaries three ways, so that a person can choose.

    python tools/store-catalog/compare.py --catalog published.json --out comparison

* published: the sentences the app shows today, read from the published catalogue. Costs nothing.
* glossary:  the same text model, asked for a short English sentence first and then, in a second
             request, to translate it with Minecraft's own names.
* gemma:     a newer small model, with the same instructions as `glossary`.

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

GLOSSARY_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "glossary.json")
GEMMA = "@cf/google/gemma-4-26b-a4b-it"
ARMS = {"glossary": lib.DEFAULT_TEXT_MODEL, "gemma": GEMMA}
OTHERS = [lang for lang in lib.LANGS if lang != "en"]

TARGET_CHARS = 120
DIRECT = (" Start with what it does, usually with a verb: never open with 'This mod', 'This plugin' or "
          "'The ... plugin', and do not repeat the project's name, which the reader already sees. "
          f"Keep the English sentence under {TARGET_CHARS} characters: the main thing it does, not a list of "
          "its features.")
# The second request only translates. The names of the game go here and nowhere else: given them with
# the request for the English sentence, the models wrote Spanish words into it.
TRANSLATE_SYSTEM = (
    "You translate one sentence that describes a Minecraft mod or server plugin. Say exactly what the English "
    "says, adding nothing and leaving nothing out. Third person, present tense, plain words, no exclamation "
    "marks. Keep the names of mods and plugins as they are, and use each language's in-game name for items, "
    "blocks, creatures and enchantments. \"Vanilla\" means the unmodified game: leave that word as it is.")
# What has been written for "sign" and is not the game's word.
_WRONG_SIGN = re.compile(r"(?<!\w)(cartels|señal|señales|signo|signos)(?!\w)", re.IGNORECASE)
_OPENING = re.compile(r"^(this|the)\b[^.]{0,60}?\b(mod|plugin)\b", re.IGNORECASE)


def load_glossary(path=GLOSSARY_FILE):
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


def terms_in(text, glossary):
    """The glossary terms a text names, singular or plural."""
    return [term for term in glossary
            # Not "sign in" nor "sign-up", which are about accounts rather than the block.
            if re.search(rf"\b{re.escape(term)}(?:(?:s|es)\b|\b(?![- ](?:in|up)\b))", text or "", re.IGNORECASE)]


def uses(forms, text, lang):
    """Whether a translation has the game's name, singular or plural, as whole words."""
    if lang == "de":    # it declines and makes compounds, so the name may be part of a longer word
        return any(form.lower() in text.lower() for form in forms)
    return any(re.search(rf"(?<!\w){re.escape(form)}(?!\w)", text, re.IGNORECASE) for form in forms)


def named_as(lang, forms):
    one, many = forms
    return f"{lang}={one}" + (f" (plural {many})" if many != one else "")


# "vanilla" turned into the flavour.
_FLAVOUR = {"es": "vainilla", "de": "vanille", "fr": "vanille", "pt": "baunilha"}


def foreign_in(english, glossary):
    """The game names of another language that slipped into an English sentence."""
    return [form for term, languages in glossary.items() for forms in languages.values()
            for form in sorted(set(forms))
            if form.lower() not in (term, term + "s")       # "Spawner" is German and English alike
            and re.search(rf"(?<!\w){re.escape(form)}(?!\w)", english, re.IGNORECASE)]


def english_messages(facts):
    """The catalogue's request for the English sentence alone, with the instructions on trial."""
    messages = lib.summary_messages(facts, ["en"])
    return [{"role": "system", "content": messages[0]["content"] + DIRECT}, messages[1]]


def translation_messages(english, glossary):
    system = TRANSLATE_SYSTEM
    found = terms_in(english, glossary)
    if found:
        names = "; ".join(
            f"{term}: " + ", ".join(named_as(lang, glossary[term][lang]) for lang in OTHERS) for term in found)
        system += " The game's own names: " + names + "."
    names = ", ".join(f'"{lang}" ({lib.LANG_NAMES[lang]})' for lang in OTHERS)
    user = (f"Reply with ONE JSON object whose keys are {names}, each the translation of this sentence:\n"
            + json.dumps({"en": english}, ensure_ascii=False))
    return [{"role": "system", "content": system}, {"role": "user", "content": user}]


def reply_text(result):
    """The text of a chat reply in the OpenAI shape, which newer models answer with."""
    choices = result.get("choices") if isinstance(result, dict) else None
    if not choices:
        return None
    return ((choices[0] or {}).get("message") or {}).get("content") or ""


def write(models, messages, languages):
    """The text model's reply. Raises ApiError when there is no text, so that it is never read as
    'the model had nothing to say'."""
    schema = lib.summary_schema(languages)
    if models.text_model != GEMMA:
        raw = models.write(messages, schema)
    else:
        # It reasons unless told not to, and the reasoning is billed and can use up the whole reply.
        result = models._cloudflare(models.text_model, {
            "messages": messages, "max_completion_tokens": 700, "temperature": 0.2,
            "response_format": schema, "chat_template_kwargs": {"enable_thinking": False}})
        usage = (result or {}).get("usage") or {}
        models.neurons.add(models.text_model,
                           usage.get("prompt_tokens", len(json.dumps(messages)) // 3),
                           usage.get("completion_tokens", 700))
        raw = reply_text(result)
        if raw is None:
            raw = (result or {}).get("response")
    if not raw:
        raise lib.ApiError(0, "the reply had no text")
    return raw


def sentences_in(raw):
    """What the model wrote, before anything is thrown away."""
    match = None if isinstance(raw, dict) else re.search(r"\{.*\}", raw or "", re.DOTALL)
    try:
        data = raw if isinstance(raw, dict) else json.loads(match.group(0)) if match else {}
    except ValueError:
        return {}
    return {lang: " ".join(str(data[lang]).split()) for lang in lib.LANGS if data.get(lang)}


def one_arm(models, facts, glossary):
    """(summaries the verifier kept, whether there was a usable English sentence, what was thrown away).

    The last one is {lang: (why, sentence)}: "format" for too long or with "!", "checker" for the
    verifier's refusal."""
    written = sentences_in(write(models, english_messages(facts), ["en"]))
    english = lib.read_summaries(written, ["en"]).get("en")
    if not english:
        return {}, False, {lang: ("format", text) for lang, text in written.items() if lang == "en"}

    translated = sentences_in(write(models, translation_messages(english, glossary), OTHERS))
    written = {**{lang: text for lang, text in translated.items() if lang in OTHERS}, "en": english}
    summaries = lib.read_summaries(written, lib.LANGS)
    dropped = {lang: ("format", text) for lang, text in written.items() if lang not in summaries}
    judged = {
        "one_line_description": facts["one_line_description"], "details": facts["details"],
        **{f"summary_{lang}": text for lang, text in summaries.items()}}
    answers = models.decide(judged, lib.verify_questions(list(summaries)))
    kept = lib.check_summaries(answers, summaries)
    dropped.update({lang: ("checker", text) for lang, text in summaries.items() if lang not in kept})
    return kept, True, dropped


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

    take(lambda s: "sign" in terms_in(s.get("en"), glossary), count // 6)
    take(lambda s: bool(terms_in(s.get("en"), glossary)), count // 6)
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
        for term in terms_in(text["en"], glossary):
            for lang in OTHERS:
                if lang in text:
                    named += 1
                    used += uses(glossary[term][lang], text[lang], lang)
    return {
        "asked": len(texts),
        "with a summary": len(kept),
        **{f"kept {lang}": sum(1 for t in kept if lang in t) for lang in OTHERS},
        "refused by the checker": refused(rows, arm, "checker"),
        "refused as too long or with '!'": refused(rows, arm, "format"),
        "opens with 'This/The … mod'": sum(1 for t in kept if _OPENING.match(t["en"])),
        f"English over {TARGET_CHARS} characters": sum(1 for t in kept if len(t["en"]) > TARGET_CHARS),
        "English over 170 characters": sum(1 for t in kept if len(t["en"]) > lib.MAX_SUMMARY_CHARS),
        "game names used": f"{used} of {named}",
        "English with another language's names": sum(1 for t in kept if foreign_in(t["en"], glossary)),
        "'vanilla' translated as the flavour": sum(
            1 for t in kept for lang, word in _FLAVOUR.items() if word in t.get(lang, "").lower()),
        "wrong Spanish for 'sign'": sum(
            len(_WRONG_SIGN.findall(t.get("es", ""))) for t in kept if "sign" in terms_in(t["en"], glossary)),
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
                row["arms"][arm], _, row["dropped"][arm] = one_arm(models, facts, glossary)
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
    glossary = load_glossary()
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
