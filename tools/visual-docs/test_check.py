"""python -m unittest discover -s tools/visual-docs"""
import unittest

import check

VIEW = "McServerLauncher/Views/ServerBackupsView.axaml"
GIFS = {"docs/media/en/backups.gif", "docs/media/es/backups.gif"}
DEMO = {"web/assets/demo/demo.js"}


class LeftBehind(unittest.TestCase):
    def test_a_view_alone_misses_both(self):
        self.assertEqual(2, len(check.left_behind({VIEW}, "")))

    def test_with_both_nothing_is_missing(self):
        self.assertEqual([], check.left_behind({VIEW} | GIFS | DEMO, ""))

    def test_the_gif_of_one_language_is_not_enough(self):
        self.assertEqual(1, len(check.left_behind({VIEW, "docs/media/en/backups.gif"} | DEMO, "")))

    def test_each_reason_excuses_only_its_own(self):
        self.assertEqual(1, len(check.left_behind({VIEW}, "No new GIF: only a binding changed")))
        self.assertEqual([], check.left_behind({VIEW}, "- No new GIF: a binding\r\n- No demo change: a binding\r\n"))

    def test_the_template_and_an_empty_reason_excuse_nothing(self):
        self.assertEqual(2, len(check.left_behind({VIEW}, "<!--\nNo new GIF: why\n-->\nNo new GIF:\nNo demo change: \n")))

    def test_code_without_a_view_asks_for_nothing(self):
        self.assertEqual([], check.left_behind({"McServerLauncher/Services/BackupService.cs"}, ""))

    def test_the_longest_path_wins(self):
        self.assertEqual(["docs/screenshots/settings.png"], check.entry("Views/ServerSettings/GameSection.axaml")[0])
        self.assertEqual([], check.entry("Views/ServerSettings/WorldSection.axaml")[0])


if __name__ == "__main__":
    unittest.main()
