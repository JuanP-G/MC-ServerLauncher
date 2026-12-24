"""Tests for tools/generate-store-summaries.py, run with the catalogue's own. No network.

    python -m unittest discover -s tools/store-catalog
"""

import contextlib
import importlib.util
import io
import json
import os
import sys
import tempfile
import unittest
import urllib.error
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import catalog_lib as lib  # noqa: E402

_spec = importlib.util.spec_from_file_location(
    "generate_store_summaries", os.path.join(HERE, "..", "generate-store-summaries.py"))
generator = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(generator)


class Generating(unittest.TestCase):
    def setUp(self):
        self.slugs = [f"mod{i:03}" for i in range(150)]          # three requests of up to 50
        self._saved = (generator.SUMMARIES, generator.OUTPUT, urllib.request.urlopen,
                       lib.time.sleep, sys.argv)
        generator.SUMMARIES = {s: {lang: "Text." for lang in generator.LANGS} for s in self.slugs}
        generator.OUTPUT = os.path.join(tempfile.mkdtemp(prefix="summaries-test-"), "out.json")
        lib.time.sleep = lambda seconds: None
        sys.argv = ["generate-store-summaries.py"]

    def tearDown(self):
        (generator.SUMMARIES, generator.OUTPUT, urllib.request.urlopen,
         lib.time.sleep, sys.argv) = self._saved

    def modrinth(self, gone=(), failures=0):
        """Answers like Modrinth, after failing the batch with mod100 `failures` times."""
        left = [failures]

        def answer(request, timeout=None):
            query = urllib.parse.urlparse(request.full_url).query
            asked = json.loads(urllib.parse.parse_qs(query)["ids"][0])
            if "mod100" in asked and left[0]:
                left[0] -= 1
                raise urllib.error.HTTPError(request.full_url, 503, "unavailable", {}, io.BytesIO(b""))
            found = [{"id": "id-" + s, "slug": s, "title": s} for s in asked if s not in gone]
            return io.BytesIO(json.dumps(found).encode())

        urllib.request.urlopen = answer

    def generate(self):
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            return generator.main()

    def written(self):
        with open(generator.OUTPUT, encoding="utf-8") as handle:
            return json.load(handle)["summaries"]

    def test_the_languages_are_the_catalogues_with_spanish_first(self):
        self.assertEqual("es", generator.LANGS[0])
        self.assertEqual(sorted(lib.LANGS), sorted(generator.LANGS))

    def test_modrinth_is_read_through_the_library(self):
        def no_network(request, timeout=None):
            raise AssertionError("asked Modrinth without going through the library")

        urllib.request.urlopen = no_network
        saved = lib.fetch_projects
        lib.fetch_projects = lambda ids: {"id-" + s: {"id": "id-" + s, "slug": s, "title": s} for s in ids}
        try:
            self.assertEqual(0, self.generate())
        finally:
            lib.fetch_projects = saved

        self.assertEqual("mod000", self.written()["id-mod000"]["slug"])

    def test_a_batch_modrinth_does_not_answer_writes_nothing(self):
        self.modrinth(failures=100)

        self.assertEqual(1, self.generate())

        self.assertFalse(os.path.exists(generator.OUTPUT))

    def test_a_passing_failure_is_retried(self):
        self.modrinth(failures=1)

        self.assertEqual(0, self.generate())

        self.assertEqual(150, len(self.written()))

    def test_a_project_that_is_gone_is_still_dropped(self):
        self.modrinth(gone=("mod007",))

        self.assertEqual(0, self.generate())

        self.assertEqual(149, len(self.written()))


if __name__ == "__main__":
    unittest.main()
