"""The download statistics count downloads of the app, not of what travels beside it."""

import os
import pathlib
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
import collect_stats  # noqa: E402
import stats_report  # noqa: E402

ASSETS = ["App-Setup.exe", "App-Setup.exe.sig2", "App-Setup.exe.sig", "App.AppImage.sha256", "SHA256SUMS.txt"]


class Signatures(unittest.TestCase):
    def test_a_signature_is_not_saved_as_a_download(self):
        def answer(path, token):
            if path == "":
                return {"stargazers_count": 1, "forks_count": 0, "subscribers_count": 0, "open_issues_count": 0}
            return [{"tag_name": "v1", "assets": [{"name": n, "download_count": 5} for n in ASSETS]}]

        real, collect_stats.get = collect_stats.get, answer
        self.addCleanup(setattr, collect_stats, "get", real)
        with tempfile.TemporaryDirectory() as folder:
            collect_stats.collect_repo(pathlib.Path(folder), "2026-01-01", "token")
            saved = collect_stats.read_rows(pathlib.Path(folder) / "downloads.csv")
            checksums = collect_stats.read_rows(pathlib.Path(folder) / "checksums.csv")

        self.assertEqual(["App-Setup.exe"], [r["asset"] for r in saved])
        self.assertEqual(["App.AppImage.sha256", "SHA256SUMS.txt"], [r["asset"] for r in checksums])

    def test_a_checksum_counts_for_the_system_that_updates_with_it(self):
        names = ["SHA256SUMS.txt", "App.AppImage.sha256", "App-Intel.dmg.sha256", "App-AppleSilicon.dmg.sha256"]
        rows = [{"date": "2026-01-01", "asset": n, "downloads": "5"} for n in names]

        self.assertEqual({"Windows": 5, "Linux": 5, "macOS": 10},
                         dict(stats_report.totals_on(rows, "2026-01-01")))

    def test_the_signatures_already_saved_are_left_out_of_the_totals(self):
        # Or the history would show a drop on the day they stopped being saved.
        # Checksums never got that far.
        rows = [{"date": "2026-01-01", "asset": n, "downloads": "5"} for n in ASSETS[:3]]

        self.assertEqual({"Windows": 5}, dict(stats_report.totals_on(rows, "2026-01-01")))


if __name__ == "__main__":
    unittest.main()
