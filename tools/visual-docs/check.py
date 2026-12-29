#!/usr/bin/env python3
"""
A change in how the app looks also changes the two places that show the app: the pictures of the
README and the simulation on the website. This says which ones, and fails when they were left behind:

    python tools/visual-docs/check.py [base, origin/main unless given]

A pull request that changes a view without changing what is seen says so in its description, with the reason:

    No new GIF: <why>
    No demo change: <why>

The description comes in the PR_BODY environment variable (see .github/workflows/visual-docs.yml).
"""
import os
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
APP = "McServerLauncher/"
DEMO = ("web/assets/demo/demo.js", "web/assets/demo/demo.css")

# Each view: the pictures that show it and whether the simulation has it. A picture without a folder is a
# GIF or an image of docs/media/en and docs/media/es, the two of them. The longest path that fits wins.
VIEWS = {
    "App.axaml": (["tour.gif", "docs/screenshots/main.png"], True),
    "Styles/": (["tour.gif", "docs/screenshots/main.png"], True),
    "Controls/BeforeAfterView.axaml": ([], True),
    "Controls/NoticeGlyph.axaml": (["update.gif"], True),
    "Controls/NoticeStrip.axaml": (["update.gif"], True),
    "Views/MainWindow.axaml": (["tour.gif", "console.gif", "docs/screenshots/main.png"], True),
    "Views/ServerChatView.axaml": (["chat.gif"], True),
    "Views/ServerCardView.axaml": (["tour.gif", "docs/screenshots/main.png"], True),
    "Views/NewServerView.axaml": (["create.gif", "docs/screenshots/new-server.png"], True),
    "Views/WorldPickerView.axaml": (["world.gif", "create.gif"], True),
    "Views/ServerTypePicker.axaml": (["create.gif", "docs/screenshots/new-server.png"], True),
    "Views/ServerModsView.axaml": (["mods.gif", "modpack-tab.png", "docs/screenshots/mods-plugins.png"], True),
    "Views/ModDetailsView.axaml": (["mods.gif"], True),
    "Views/InstallStateButton.axaml": (["mods.gif", "docs/screenshots/mods-plugins.png"], True),
    "Views/ModpackInstallView.axaml": (["modpack-review.png", "modpack-conflicts.png", "modpack-done.png"], True),
    "Views/ModpackPickerView.axaml": (["modpack-search.png", "modpack-details.png"], True),
    "Views/MissingFilesView.axaml": (["modpack-incomplete.png"], False),
    "Views/ServerBackupsView.axaml": (["backups.gif"], True),
    "Views/TunnelsView.axaml": (["internet.gif", "network.gif"], True),
    "Views/PlayersTabView.axaml": (["tour.gif", "docs/screenshots/players.png"], True),
    "Views/PlayerActionsView.axaml": (["tour.gif", "docs/screenshots/players.png"], True),
    "Views/PlayerBanQuestion.axaml": ([], True),
    "Views/PlayerDetailsView.axaml": (["docs/screenshots/player-profile.png", "docs/screenshots/player-blocks.png"], True),
    "Views/StatListView.axaml": (["docs/screenshots/player-blocks.png"], True),
    "Views/GamePictureView.axaml": (["docs/screenshots/player-profile.png", "docs/screenshots/player-blocks.png"], True),
    "Views/PlayerHeadView.axaml": (["tour.gif", "docs/screenshots/players.png"], True),
    "Views/ServerSettingsView.axaml": (["docs/screenshots/settings.png"], True),
    "Views/ServerSettings/": ([], True),
    "Views/ServerSettings/GameSection.axaml": (["docs/screenshots/settings.png"], True),
    "Views/ServerSettings/HorizonVersionCard.axaml": ([], False),
    "Views/ServerSettings/NativeConfigCard.axaml": ([], False),
    "Views/SettingsView.axaml": (["tour.gif"], True),
    "Views/NewsView.axaml": (["update.gif", "tour.gif"], True),
    "Views/NewsBadge.axaml": ([], True),
    "Views/NewsLightbox.axaml": ([], True),
    "Views/NewsMediaCard.axaml": ([], True),
    "Views/AboutView.axaml": ([], True),
    "Views/InviteButton.axaml": (["invite.gif"], True),
    "Views/InviteView.axaml": (["invite.gif"], True),
    "Views/JoinNoticeView.axaml": (["invite.gif"], True),
    "Views/ColorChooser.axaml": ([], True),
    "Views/PerformanceSolutionsView.axaml": ([], False),
    "Views/BlockedLaunchWindow.axaml": ([], False),
    "Views/DeleteServerDialog.axaml": ([], False),
    "Views/MissingDependenciesDialog.axaml": ([], False),
    "Views/PlayitApiKeyDialog.axaml": ([], False),
}


def git(*args):
    return subprocess.run(["git", "-C", str(ROOT), "-c", "core.quotepath=off", *args], check=True,
                          capture_output=True, encoding="utf-8").stdout.split("\n")


def files_of(picture):
    """A picture of docs/media is two files, one per language."""
    return [picture] if "/" in picture else ["docs/media/%s/%s" % (code, picture) for code in ("en", "es")]


def entry(view):
    """The line of VIEWS for a view, or None."""
    keys = [k for k in VIEWS if view == k or (k.endswith("/") and view.startswith(k))]
    return VIEWS[max(keys, key=len)] if keys else None


def stale_table(views):
    """What the table says that is no longer true, so that it cannot rot in silence."""
    wrong = ["%s is not in VIEWS: add it, with the pictures that show it" % v for v in views if entry(v) is None]
    wrong += ["VIEWS names %s, which does not exist" % k for k in VIEWS
              if not any(v == k or (k.endswith("/") and v.startswith(k)) for v in views)]
    wrong += ["VIEWS names %s, which does not exist" % f for f in sorted(
        {f for pictures, _ in VIEWS.values() for p in pictures for f in files_of(p)}) if not (ROOT / f).exists()]
    return wrong


def reason(body, label):
    """The reason after `label:` in the description; the comments of the template do not count."""
    text = re.sub(r"<!--.*?-->", "", body, flags=re.S)
    found = re.search(r"^[ \t>*-]*%s:[ \t]*(\S.*)$" % re.escape(label), text, flags=re.M | re.I)
    return found.group(1).strip() if found else None


def left_behind(changed, body):
    """What the changed views show and nobody updated."""
    views = sorted(f[len(APP):] for f in changed if f.startswith(APP) and f.endswith(".axaml"))
    known = [(v, entry(v)) for v in views if entry(v)]
    wrong = []
    if not reason(body, "No new GIF"):
        for view, (pictures, _) in known:
            if pictures and not any(all(f in changed for f in files_of(p)) for p in pictures):
                wrong.append("%s changed and none of its pictures did: %s. Record again the ones that show the "
                             "change, in both languages, or write 'No new GIF: <why>' in the description"
                             % (view, ", ".join(pictures)))
    shown = [view for view, (_, demo) in known if demo]
    if shown and not any(f in changed for f in DEMO) and not reason(body, "No demo change"):
        wrong.append("%s changed and the simulation of the website did not: update web/assets/demo/demo.js or "
                     "demo.css, or write 'No demo change: <why>' in the description" % ", ".join(shown))
    return wrong


def main():
    base = git("merge-base", sys.argv[1] if len(sys.argv) > 1 else "origin/main", "HEAD")[0]
    changed = set(git("diff", "--name-only", base) + git("ls-files", "--others", "--exclude-standard")) - {""}
    views = [f[len(APP):] for f in git("ls-files", "--cached", "--others", "--exclude-standard", "--", APP)
             if f.endswith(".axaml") and (ROOT / f).exists()]
    wrong = stale_table(views) + left_behind(changed, os.environ.get("PR_BODY", ""))
    for line in wrong:
        print(("::error::" if os.environ.get("GITHUB_ACTIONS") else "- ") + line)
    if not wrong:
        print("The pictures and the simulation are in step with the views.")
    return 1 if wrong else 0


if __name__ == "__main__":
    sys.exit(main())
