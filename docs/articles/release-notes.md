# Release notes

*(Versión en español: [release-notes.es.md](release-notes.es.md))*

What the app says about a release lives in one file per version, written as **articles**: each change is
explained for the people it matters to, and for the ones who want to know how it was done. The News
section of the app shows them, and the notes of the GitHub release are written from the same file.

Every release has its file, the old ones included: they were converted from their plain text, with
tags and the five languages. The `Whatsnew_x_y_z` resource keys no longer exist.

## Where it lives

`McServerLauncher/Resources/Releases/X.Y.Z.json`, embedded in the app. The version also goes at the top
of `Entries` in `Services/Changelog.cs`, with `null` instead of a resource key.

`ReleaseNotesParser` reads it and refuses anything it does not understand, naming the field
(`$.notes[0].changes[1].why: missing`). `ReleaseNotesTests` parses every file, so a mistake is found
when the tests run and never on a user's screen.

## The file

```json
{
  "schema": 1,
  "version": "1.23.4",
  "date": "2026-12-04",
  "notes": [ { "id": "console-utf8", "kind": "fix", "...": "..." } ]
}
```

A release is a list of **notes**, one per change worth explaining. Small fixes can share a note.

| Field | Required | What it is |
| --- | --- | --- |
| `id` | yes | Lower case, digits and hyphens. Unique inside the release. |
| `kind` | yes | `feature`, `improvement`, `fix` or `security`: the colour and the word of the tag. |
| `areas` | yes | What it touches, from the list below. The News filter and the audience are made of them. |
| `title` | yes | One line. |
| `summary` | yes | Two sentences that say what changed and why a person would care. |
| `sections` | no | `{ heading, body }` pairs: what was wrong, what changes, who it is for. |
| `steps` | no | `{ title, items }`: what the person has to do, in order. Only if they have to do something. |
| `callout` | no | A closing box, `note` or `important`. Only when the reader has to do or watch out for something; "nothing to do" is not worth a box. |
| `audience` | no | Who it is for: `{ serverType, tunnel }`. Any field set must match; no audience means everybody. |
| `media` | no | Pictures: `image`, `gif`, or `compare` (a before and an after with a bar to drag). |
| `mediaLayout` | no | How the pictures are laid out: `gallery` (the default), `showcase` or `side`. See *Pictures*. |
| `changes` | no | The technical part, below. |
| `prs` | no | Pull request numbers. Those named by a change are added automatically. |

Areas: `servers`, `console`, `tunnels`, `playit`, `bedrock`, `java`, `mods`, `backups`, `performance`,
`network`, `security`, `interface`, `updates`, `docs`. A new one is added to `KnownAreas` in
`ReleaseNotesParser`, so a typo cannot create one by accident.

### Texts and languages

Every text is an object keyed by language: `{ "es": "…", "en": "…" }`. **Spanish and English are
required**; `pt`, `fr` and `de` are optional and fall back to English, the same rule the notices file
follows. A text in a language the app does not have is refused.

### The technical part

Each entry of `changes` is a file of the release and answers three questions, because the diff already
shows *which* lines moved:

- **what**: what the file does now, in a sentence;
- **how**: how it works, enough to read the diff without getting lost;
- **why**: what was wrong before, or what was tried and rejected.

`file` is a path inside the repository and `status` is `new` or `modified`. `pr` links the change to its
pull request. The app links each file to its place in the release's tag (`ReleaseLinks.File`), so the
link still shows what the release shipped after `main` has moved on, and each pull request to its
list of changed files.

### Pictures

`media` entries name files by plain name (no folders). A `compare` has `file` (before) and `after`.
Give every picture a `caption`: it is what a screen reader reads.

Each note picks its layout with `mediaLayout`:

| Value | What the reader sees | Good for |
| --- | --- | --- |
| `gallery` | Framed pictures with their captions, two to a row when they fit. A `compare` takes a whole row. | Most notes. |
| `showcase` | One large picture and thumbnails under it to change which. | Several screenshots of the same screen. |
| `side` | The summary and then each section with a picture beside it, on alternating sides; in a narrow window the picture goes under its text. Pictures with no text left to go with, and every `compare`, follow as a gallery. | A walk through, one picture per section. |

A picture is never drawn larger than it was made, nor taller than 420 units: capture it at the size it
should be read at. The reader can enlarge any of them inside the app.

### Where the notes are read

Novedades shows the list on the left and the article on the right. **Summary** is the summary, the
sections, the steps and the pictures; **Technical** is every change with its file, what, how and why, and
links to the file and to the pull request. The **Filter** button unfolds the chips (all, new, fixes,
security, notices, "for me"). "For me" and the green mark come from `audience`: the app compares it with
the user's own servers, so an article about Paper servers is marked only for whoever has one. Media files
go in `Resources/Releases/Media/X.Y.Z/` and are embedded in the app. A picture or recording that shows the app's text goes in the folder of its language (`es/`, `en/`, `pt/`, `fr/`, `de/`; English is the fallback, then the release's own folder). A GIF plays while its article is on screen.

## Checklist for a release

1. Create `Resources/Releases/X.Y.Z.json`. Start from the previous release's file.
2. Add `(new Version(X, Y, Z), null)` at the top of `Entries`.
3. Run the tests: they check the file parses, that its name is its version and that the table lists it.
4. Write the GitHub release from the same file: its summary, then one line per note with its pull
   requests.
