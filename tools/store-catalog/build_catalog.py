#!/usr/bin/env python3
"""Builds the store catalogue the app downloads.

    python tools/store-catalog/build_catalog.py build --out catalog-data
    python tools/store-catalog/build_catalog.py probe sodium
    python tools/store-catalog/build_catalog.py status --out catalog-data

`build` lists the most downloaded Modrinth projects that support a recent Minecraft version, and for
each one that is new, or whose text changed, or that was made by an older pipeline, asks the models
for its topic and its summaries. It stops when the day's free allowance is spent and picks up from
there the next day: what a run made is saved every 25 entries and at the end, also when something
failed on the way, and an entry that is up to date is never asked about again.

`probe` runs one project and prints what the models answered, raw. Run it first with a new token, or
after changing the questions: it is the quickest way to see an answer's shape or a refusal.

`evaluate.py` measures the same pipeline against the hand-labelled projects. When the pipeline id
changes (a different model, new questions) `build` runs that measurement first and publishes nothing
if it falls below the gate: a model that got worse must not replace one that did not.

Output, in --out: store-catalog.json (readable, diffable), store-catalog.json.gz (what the app
downloads) and meta.json. See catalog_lib.py for the environment variables.
"""

import argparse
import datetime
import gzip
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import catalog_lib as lib  # noqa: E402

CATALOG = "store-catalog.json"
GZIPPED = "store-catalog.json.gz"
META = "meta.json"


def load_catalog(folder):
    path = os.path.join(folder, CATALOG)
    if os.path.exists(path):
        with open(path, encoding="utf-8") as handle:
            data = json.load(handle)
        if isinstance(data.get("projects"), dict):
            return data
    return {"version": 1, "projects": {}}


def load_failing(folder):
    """The projects whose last try failed."""
    path = os.path.join(folder, META)
    if not os.path.exists(path):
        return set()
    with open(path, encoding="utf-8") as handle:
        return set(json.load(handle).get("failing", []))


def forget_gone(catalog, present):
    """Drops the entries of projects Modrinth no longer has, and returns how many.

    Only an answer that came back whole counts: a failed request, or one missing an implausible part
    of the catalogue, drops nothing. Leaving the most downloaded is not being gone.
    """
    unseen = sorted(set(catalog["projects"]) - present)
    if not unseen:
        return 0
    try:
        found = lib.fetch_projects(unseen)
    except Exception as err:
        print(f"  ! Modrinth, checking what is gone: {type(err).__name__}: {err}", file=sys.stderr)
        return 0
    gone = [pid for pid in unseen if pid not in found]
    if len(gone) > max(25, len(catalog["projects"]) // 20):
        print(f"::warning::{len(gone)} projects missing from Modrinth's answer: none was forgotten")
        return 0
    for pid in gone:
        del catalog["projects"][pid]
    return len(gone)


def save_catalog(folder, catalog, pipeline, changed=True, failing=None):
    """Writes the three files.

    Sorted keys, no spaces in the gzip and a timestamp that only moves when something was made: a
    run that finds everything current rewrites identical bytes, so the branch has nothing to commit
    and every installed app keeps its ETag instead of downloading megabytes for no news.
    """
    os.makedirs(folder, exist_ok=True)
    catalog["version"] = 1
    catalog["pipeline"] = pipeline
    if changed or "generated" not in catalog:
        catalog["generated"] = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%MZ")

    with open(os.path.join(folder, CATALOG), "w", encoding="utf-8", newline="\n") as handle:
        json.dump(catalog, handle, ensure_ascii=False, sort_keys=True, indent=0)
        handle.write("\n")
    compact = json.dumps(catalog, ensure_ascii=False, sort_keys=True, separators=(",", ":"))
    # mtime=0: the same catalogue is the same bytes, so the app's ETag does not change for nothing.
    with open(os.path.join(folder, GZIPPED), "wb") as handle:
        handle.write(gzip.compress(compact.encode("utf-8"), 9, mtime=0))

    counts = {
        "projects": len(catalog["projects"]),
        "with_topic": sum(1 for e in catalog["projects"].values() if "t" in e),
        "with_summary": sum(1 for e in catalog["projects"].values() if "s" in e),
    }
    meta_path = os.path.join(folder, META)
    meta = json.load(open(meta_path, encoding="utf-8")) if os.path.exists(meta_path) else {}
    meta.update({"pipeline": pipeline, "generated": catalog["generated"], **counts})
    if failing is not None:
        meta.pop("failing", None)
        if failing:
            meta["failing"] = sorted(failing)
    with open(meta_path, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(meta, handle, indent=1, sort_keys=True)
        handle.write("\n")
    return counts


def candidates(limit, versions):
    """(project id, kind) for the projects worth having an entry for, most downloaded first."""
    mods = lib.list_projects("mod", versions, limit)
    plugins = lib.list_projects("plugin", versions, limit)
    ordered, seen = [], set()
    # Interleaved, so a short budget does not spend itself all on mods or all on plugins.
    for pair in zip(mods, plugins):
        for kind, pid in zip(("mod", "plugin"), pair):
            if pid not in seen:
                seen.add(pid)
                ordered.append((pid, kind))
    for kind, pids in (("mod", mods[len(plugins):]), ("plugin", plugins[len(mods):])):
        for pid in pids:
            if pid not in seen:
                seen.add(pid)
                ordered.append((pid, kind))
    return ordered


class Run:
    """What one build has done so far, and why it stopped if it did."""

    def __init__(self, failing):
        self.done = self.skipped = self.failed = self.in_a_row = 0
        self.failing = failing          # the projects whose last try failed
        self.present = set()            # the projects Modrinth has answered with in this run
        self.stopped = None
        self.broken = False             # stopped because something is wrong, not because the day's allowance is spent

    def stop(self, why, broken=False):
        self.stopped, self.broken = why, broken

    def succeeded(self, pid):
        self.done += 1
        self.in_a_row = 0
        self.failing.discard(pid)

    def current(self, pid):
        self.skipped += 1
        self.failing.discard(pid)

    def failure(self, pid, name, err):
        if isinstance(err, lib.ApiError) and err.out_of_budget:
            self.stop("the account's free allowance is spent")
            return
        self.failed += 1
        # One that failed last time too says nothing new about the service: counted again,
        # ten of them would end every run before it reached anything added after them.
        if pid not in self.failing:
            self.in_a_row += 1
            self.failing.add(pid)
        print(f"  ! {name}: {type(err).__name__}: {err}", file=sys.stderr)
        # In a row: a long run meets the odd bad reply, which is not a reason to end it.
        if self.in_a_row >= 10:
            self.stop("too many failures in a row", broken=True)


def passes_gate(models, topics, previous, pipeline, gate):
    """Measures a pipeline that has changed before it publishes anything."""
    print(f"Pipeline {previous or '(none)'} -> {pipeline}: measuring it before it publishes anything.")
    import evaluate
    if evaluate.run(models, topics, gate=gate):
        return True
    print("Below the gate: the catalogue was not touched.")
    return False


def make_entry(run, models, catalog, pid, kind, project, topics, pipeline, with_summary):
    """Brings one project's entry up to date. False when it already was and nothing was done."""
    try:
        fingerprint = lib.fingerprint(lib.describe(project, kind), pipeline)
        existing = catalog["projects"].get(pid)
        if existing and existing.get("h") == fingerprint:
            run.current(pid)
            return False
        if not models.neurons.has_room():
            run.stop("the day's budget is spent")
            return True
        catalog["projects"][pid] = lib.entry_for(models, project, kind, topics, pipeline,
                                                 with_summary=with_summary)
        run.succeeded(pid)
    except Exception as err:    # one odd project or reply must not cost the whole run
        run.failure(pid, project.get("slug", pid), err)
    return True


def make_entries(run, models, catalog, queue, topics, pipeline, args):
    """Goes through the queue until it ends or something stops the run, saving every 25 made."""
    for start in range(0, len(queue), 50):
        chunk = queue[start:start + 50]
        try:
            projects = lib.fetch_projects([pid for pid, _ in chunk])
        except Exception as err:    # whatever it is, what was made so far still has to be published
            print(f"  ! Modrinth: {type(err).__name__}: {err}", file=sys.stderr)
            run.stop("Modrinth did not answer", broken=True)
            return
        run.present.update(projects)
        for pid, kind in chunk:
            project = projects.get(pid)
            if project is None:
                continue
            worked = make_entry(run, models, catalog, pid, kind, project, topics, pipeline,
                                with_summary=not args.no_summaries)
            if run.stopped:
                return
            if worked and run.done and run.done % 25 == 0:
                save_catalog(args.out, catalog, pipeline, failing=run.failing)
                print(f"  {run.done} done, ~{models.neurons.spent:.0f} neurons")


def finish(run, models, catalog, pipeline, out):
    """Forgets what is gone, saves, says what happened and returns the exit code."""
    if run.broken:      # the run may end well: GitHub still has to flag it
        print(f"::warning::Stopped early: {run.stopped}")
    forgotten = 0 if run.broken else forget_gone(catalog, run.present)
    if forgotten:
        print(f"Forgotten: {forgotten} that Modrinth no longer has")
    run.failing &= set(catalog["projects"]) | run.present
    counts = save_catalog(out, catalog, pipeline, changed=run.done > 0 or forgotten > 0, failing=run.failing)
    print(f"Done: {run.done} made, {run.skipped} already current, {run.failed} failed"
          f"{', stopped because ' + run.stopped if run.stopped else ''}. ~{models.neurons.spent:.0f} neurons. {counts}")
    # With something made, end well so that it gets published. With nothing, let the failure show.
    return 1 if run.broken and not run.done else 0


def build(args):
    models = lib.Models(args.text_model, args.budget)
    if not models.configured:
        print("No model configured: set CLOUDFLARE_ACCOUNT_ID and CLOUDFLARE_API_TOKEN "
              "(see catalog_lib.py). Nothing was changed.")
        return 0

    topics = lib.load_topics()
    pipeline = lib.pipeline_id(args.text_model, topics)
    catalog = load_catalog(args.out)
    previous = catalog.get("pipeline")
    if previous != pipeline and not args.skip_gate and not passes_gate(models, topics, previous, pipeline, args.gate):
        return 1

    versions = args.versions.split(",") if args.versions else lib.recent_release_versions(3)
    queue = candidates(args.limit, versions)
    print(f"{len(queue)} candidate projects for {', '.join(versions)}; "
          f"{len(catalog['projects'])} already in the catalogue.")

    run = Run(load_failing(args.out))
    make_entries(run, models, catalog, queue, topics, pipeline, args)
    return finish(run, models, catalog, pipeline, args.out)


def probe(args):
    models = lib.Models(args.text_model, args.budget)
    if not models.configured:
        print("Set CLOUDFLARE_ACCOUNT_ID and CLOUDFLARE_API_TOKEN first.")
        return 1
    topics = lib.load_topics()
    project = lib.fetch_projects([args.project])
    if not project:                                        # a slug, not an id
        project = {p["id"]: p for p in [lib.http_json(f"{lib.MODRINTH}/project/{args.project}")]}
    pid, data = next(iter(project.items()))
    kind = lib.project_kind(data)
    print(f"== {data['title']} ({pid}), a {kind}")
    print(json.dumps(lib.describe(data, kind), indent=1, ensure_ascii=False))

    question = lib.topic_question(kind, topics, seed=pid)
    answers = models.decide(lib.describe(data, kind), {"topic": question})
    print("\n-- raw topic answer --")
    print(json.dumps(answers, indent=1, ensure_ascii=False))
    print("-- read as --", lib.read_topic(answers.get("topic"), kind, topics))

    write = models.write

    def shown(messages, schema):
        raw = write(messages, schema)
        print("\n-- raw text reply --")
        print(raw if isinstance(raw, str) else json.dumps(raw, indent=1, ensure_ascii=False))
        return raw

    models.write = shown
    summaries = lib.summarise(models, data, kind)
    print("-- after the verifier --", json.dumps(summaries, ensure_ascii=False))
    print(f"\n~{models.neurons.spent:.1f} neurons")
    return 0


def status(args):
    catalog = load_catalog(args.out)
    entries = catalog["projects"].values()
    print(f"{len(catalog['projects'])} projects, pipeline {catalog.get('pipeline')}, "
          f"generated {catalog.get('generated')}")
    print(f"  with a topic: {sum(1 for e in entries if 't' in e)}; "
          f"with summaries: {sum(1 for e in entries if 's' in e)}")
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)

    def common(p):
        p.add_argument("--out", default="catalog-data", help="folder holding the catalogue")
        p.add_argument("--text-model", default=lib.DEFAULT_TEXT_MODEL)
        p.add_argument("--budget", type=float, default=9000,
                       help="neurons this run may spend (the free plan allows 10,000 a day)")

    b = sub.add_parser("build", help="make or refresh the catalogue")
    common(b)
    b.add_argument("--limit", type=int, default=2000, help="projects per kind, most downloaded first")
    b.add_argument("--versions", help="comma separated Minecraft versions; default: the three newest releases")
    b.add_argument("--no-summaries", action="store_true", help="topics only (about a sixth of the cost)")
    b.add_argument("--gate", type=float, default=0.80, help="accuracy a changed pipeline must reach")
    b.add_argument("--skip-gate", action="store_true")
    b.set_defaults(run=build)

    p = sub.add_parser("probe", help="run one project and print the raw answers")
    common(p)
    p.add_argument("project", help="a project id or slug")
    p.set_defaults(run=probe)

    s = sub.add_parser("status", help="what the catalogue holds")
    s.add_argument("--out", default="catalog-data")
    s.set_defaults(run=status)

    args = parser.parse_args(argv)
    return args.run(args)


if __name__ == "__main__":
    sys.exit(main())
