---
paths:
  - "**/*.md"
---

# Writing docs

For every Markdown file in the repo: docs, the wiki, `AGENTS.md`, `CLAUDE.md`, and everything under
`.claude/` (rules, agents, skills). History pages (`moriaengine/docs/current/08-history/`, `docs/history/`)
are exempt from "The state as it is".

## Read the page before changing it

Read the whole page first: what it covers and how it's laid out. Put the change in the section it belongs
to, in the page's style. Something outside the page's subject goes on the page that owns that subject, or
on the issue. Don't append notes at the end of a page.

Before every change, work out what the page is about from its location, name and content, and keep its
level of abstraction and detail unless told otherwise. A complete list of things belongs only in a page or
section that is declared as a catalogue of them; elsewhere, a few examples are enough.

## The state as it is

- Describe how it works now, never what was fixed or what used to happen.
- Don't say since when something works ("since #1405", "since 2026-11-03", "added in #n", "now also").
  Keep an issue number only where the reader needs it: an open gap, a decision and its reason, a follow-up.

## Conventions and facts

Make it obvious whether a sentence describes existing code or tells future code what to do.

- A fact says what existing code does: "`Thing`'s constructor reads `Color` once."
- A convention says how new code and scripts must do it, written as a rule with "must", "should" or
  "never": "A GM's "allow all" should sit in the script's `On_DenyX` override." Where a page has several,
  put them under their own heading ("Conventions", "Adding a …").
- Never write a convention as a plain description ("sits in", "is in"). The reader can't tell a rule to
  follow from what one piece of code happens to do.
