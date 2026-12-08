"""Tests for compare.py. No network: the models and Modrinth are replaced.

    python -m unittest discover -s tools/store-catalog
"""

import contextlib
import io
import json
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import catalog_lib as lib  # noqa: E402
import compare  # noqa: E402

GLOSSARY = compare.load_glossary()
GOOD = {"en": "Colours the text of signs.", "es": "Colorea el texto de los carteles.",
        "de": "Färbt den Text von Schildern.", "fr": "Colore le texte des pancartes.",
        "pt": "Colore o texto das placas."}


def project(pid="p1"):
    return {"id": pid, "slug": pid, "title": "SignColours", "description": "Colour codes on signs.",
            "categories": [], "additional_categories": [], "loaders": ["paper"], "body": ""}


class Faked(lib.Models):
    """The real request code, with Cloudflare replaced: the reply holds every language, and each of the
    two requests reads its own."""

    def __init__(self, model, reply, budget=2000):
        super().__init__(model, budget, environ={"CLOUDFLARE_ACCOUNT_ID": "a", "CLOUDFLARE_API_TOKEN": "t"})
        self.reply, self.sent = reply, []

    def _cloudflare(self, model_path, payload):
        self.sent.append((model_path, payload))
        if "questions" in payload:
            return {"answers": {key: {"noul": 0.05 if key == "unsupported" else 0.95}
                                for key in payload["questions"]}}
        return self.reply


def openai_shape(content):
    return {"choices": [{"message": {"role": "assistant", "content": content}}],
            "usage": {"prompt_tokens": 600, "completion_tokens": 200}}


class Instructions(unittest.TestCase):
    def test_only_the_terms_the_sentence_names_are_sent_to_the_translation(self):
        system = compare.translation_messages("Colours the text of signs.", GLOSSARY)[0]["content"]

        self.assertIn("sign: es=cartel (plural carteles)", system)
        self.assertNotIn("hopper", system)

    def test_the_request_for_the_english_sentence_has_no_name_in_another_language(self):
        asked = json.dumps(compare.english_messages(lib.describe(project(), "plugin")), ensure_ascii=False)

        self.assertNotIn("cartel", asked)
        self.assertNotIn("Spanish", asked)

    def test_the_translation_is_asked_only_for_the_other_languages(self):
        models = Faked(compare.GEMMA, openai_shape(json.dumps(GOOD)))

        compare.one_arm(models, lib.describe(project(), "plugin"), GLOSSARY)

        asked = [payload["response_format"]["json_schema"]["schema"]["required"]
                 for _, payload in models.sent if "response_format" in payload]
        self.assertEqual([["en"], compare.OTHERS], asked)

    def test_with_no_english_sentence_nothing_is_translated(self):
        models = Faked(compare.GEMMA, openai_shape(json.dumps({"en": ""})))

        kept, wrote, _ = compare.one_arm(models, lib.describe(project(), "plugin"), GLOSSARY)

        self.assertEqual(({}, False, 1), (kept, wrote, len(models.sent)))

    def test_every_name_has_a_singular_and_a_plural_in_each_language(self):
        for term, languages in GLOSSARY.items():
            self.assertEqual(set(compare.OTHERS), set(languages), term)
            for forms in languages.values():
                self.assertEqual(2, len(forms), term)
                self.assertTrue(all(forms), term)

    def test_a_game_name_in_another_language_is_seen_in_the_english_sentence(self):
        self.assertEqual(["aldeanos"], compare.foreign_in("Picks up aldeanos.", GLOSSARY))
        self.assertEqual([], compare.foreign_in("Moves spawners and villagers next to signs.", GLOSSARY))

    def test_a_wrong_plural_is_not_counted_as_the_games_name(self):
        forms = GLOSSARY["sign"]["es"]

        self.assertTrue(compare.uses(forms, "Colorea los carteles.", "es"))
        self.assertTrue(compare.uses(forms, "Un cartel.", "es"))
        self.assertFalse(compare.uses(forms, "Colorea los cartels.", "es"))
        self.assertTrue(compare.uses(GLOSSARY["sign"]["de"], "Der Schildhandel.", "de"))

    def test_the_catalogue_keeps_its_own_instructions(self):
        compare.english_messages(lib.describe(project(), "plugin"))

        self.assertNotIn("This mod", lib.SUMMARY_SYSTEM)

    def test_a_term_is_not_found_inside_another_word(self):
        self.assertEqual([], compare.terms_in("A design and assignment helper", GLOSSARY))
        self.assertEqual(["sign"], compare.terms_in("Edit SIGNS in place", GLOSSARY))
        self.assertEqual([], compare.terms_in("A daily sign-in reward, or sign up on the web", GLOSSARY))


class Gemma(unittest.TestCase):
    def test_its_reply_is_read_and_it_is_told_not_to_reason(self):
        models = Faked(compare.GEMMA, openai_shape(json.dumps(GOOD)))

        kept, wrote, dropped = compare.one_arm(models, lib.describe(project(), "plugin"), GLOSSARY)

        self.assertTrue(wrote)
        self.assertEqual({}, dropped)
        self.assertEqual(GOOD, kept)
        self.assertEqual({"enable_thinking": False}, models.sent[0][1]["chat_template_kwargs"])
        self.assertGreater(models.neurons.spent, 0)

    def test_what_is_thrown_away_is_kept_with_its_reason(self):
        reply = dict(GOOD, de="x" * 300)
        models = Faked(compare.GEMMA, openai_shape(json.dumps(reply)))

        kept, _, dropped = compare.one_arm(models, lib.describe(project(), "plugin"), GLOSSARY)

        self.assertNotIn("de", kept)
        self.assertEqual({"de": ("format", "x" * 300)}, dropped)

    def test_a_reply_with_no_text_is_a_failure_not_an_empty_summary(self):
        models = Faked(compare.GEMMA, openai_shape(None))

        with self.assertRaises(lib.ApiError):
            compare.one_arm(models, lib.describe(project(), "plugin"), GLOSSARY)


class Comparing(unittest.TestCase):
    def setUp(self):
        self.entries = {f"p{i}": {"s": {"en": "This plugin colours signs.", "es": "Colorea las señales."}}
                        for i in range(30)}
        self.projects = {pid: project(pid) for pid in self.entries}
        self.arms = {"glossary": Faked(lib.DEFAULT_TEXT_MODEL, {"response": json.dumps(GOOD)}),
                     "gemma": Faked(compare.GEMMA, openai_shape(json.dumps(GOOD)))}

    def test_the_sample_is_the_same_each_time_and_has_no_repeats(self):
        first = compare.sample(self.entries, GLOSSARY, 12)

        self.assertEqual(first, compare.sample(self.entries, GLOSSARY, 12))
        self.assertEqual(12, len(set(first)))

    def test_the_counts_tell_the_published_sentence_from_the_new_ones(self):
        rows, failures, stopped = compare.compare(self.entries, self.projects, ["p1"], self.arms, GLOSSARY)

        before = compare.counts(rows, "published", GLOSSARY)
        after = compare.counts(rows, "gemma", GLOSSARY)

        self.assertEqual((None, {}), (stopped, failures))
        self.assertEqual("0 of 1", before["game names used"])
        self.assertEqual("4 of 4", after["game names used"])
        self.assertEqual(1, before["opens with 'This/The … mod'"])
        self.assertEqual(0, after["opens with 'This/The … mod'"])
        self.assertEqual(1, before["wrong Spanish for 'sign'"])
        self.assertEqual(0, after["wrong Spanish for 'sign'"])
        self.assertEqual(0, after["English with another language's names"])
        self.assertEqual(0, after["'vanilla' translated as the flavour"])
        self.assertEqual(("-", 0), (before["refused by the checker"], after["refused by the checker"]))

    def test_a_spent_budget_leaves_out_the_project_only_some_arms_wrote(self):
        self.arms["gemma"] = Faked(compare.GEMMA, openai_shape(json.dumps(GOOD)), budget=1)

        rows, _, stopped = compare.compare(self.entries, self.projects, ["p1", "p2"], self.arms, GLOSSARY)

        self.assertEqual([], rows)
        self.assertIn("gemma", stopped)

    def test_it_writes_the_two_reports_and_leaves_the_catalogue_as_it_was(self):
        folder = tempfile.mkdtemp(prefix="compare-test-")
        catalog = os.path.join(folder, "published.json")
        with open(catalog, "w", encoding="utf-8") as handle:
            json.dump({"projects": self.entries}, handle)
        with open(catalog, "rb") as handle:
            before = handle.read()
        saved = (lib.Models, lib.fetch_projects)
        lib.fetch_projects = lambda ids: {i: self.projects[i] for i in ids}
        lib.Models = lambda model, budget: Faked(
            model, openai_shape(json.dumps(GOOD)) if model == compare.GEMMA else {"response": json.dumps(GOOD)})
        try:
            with contextlib.redirect_stdout(io.StringIO()):
                result = compare.main(["--catalog", catalog, "--out", folder, "--count", "3"])
        finally:
            lib.Models, lib.fetch_projects = saved

        self.assertEqual(0, result)
        with open(os.path.join(folder, "report.md"), encoding="utf-8") as handle:
            self.assertIn("- gemma: Colorea el texto de los carteles.", handle.read())
        with open(os.path.join(folder, "results.json"), encoding="utf-8") as handle:
            self.assertEqual(3, len(json.load(handle)["ids"]))
        with open(catalog, "rb") as handle:
            self.assertEqual(before, handle.read())


if __name__ == "__main__":
    unittest.main()
