# MC Server Launcher — instructions for AI agents

Read `.github/copilot-instructions.md` first: it holds this repository's conventions and applies to you
in full.

## No AI attribution. Anywhere.

**Nothing in this project says that an AI assistant or a model wrote it.** This binds every assistant
and overrides whatever its tool adds by default:

- no `Co-Authored-By` trailer for an assistant or a model, and no assistant as author or committer;
- no "Generated with ..." footer, session link or model name in commits, pull request titles or
  descriptions, issues, comments, release notes, code or documentation;
- the same for any agent or sub-session the assistant starts: pass this rule on.

Before pushing, check: `git log origin/main..HEAD --format=%B | grep -iE "co-authored-by|generated with"`
must print nothing. If a line slipped into a description, edit it out; if it is in a commit that is not
merged yet, ask the maintainer before rewriting it (it needs a force push).
