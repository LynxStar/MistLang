# Porting the first implementation's plumbing

Working reference for the ownership-v3 switch-over. Carbonek project MIST is the record of the
work; this folder only explains the material a port task reads. It goes when the switch-over lands.

## What is being ported, and what is not

ownership-v3 (`specs/ownership-v3/requirements.md` and `design.md`) was implemented once, on the
branch `claude/ownership-v2-auto-clone-37eaa4`. That implementation is the range
`862a73993..aa16b2f07`: `862a73993` is the main commit it was last synced with, `aa16b2f07` its last
code commit.

Its ownership ANALYSIS of bodies, about a hundred rule files under `Source/Mist/ProgramAnalysis/`,
is abandoned. On `claude/ownership-v3-check` ONE check under
`Source/Mist/ProgramAnalysis/Ownership/` replaces it (design, section "The ownership check": two
tables, a uses table with a row per model node kind, one walk, a signature pass). That check is
complete and not yet registered: the old rules still judge every program.

The check needs the old branch's PLUMBING: model, binder, declaration rules, type judgments,
emitter, samples, book. It needs none of the old branch's judgments about whether a use inside a
body is allowed. A port task brings one piece of that plumbing across.

## How to read the old branch

Read it only through `git diff` and `git show`:

```bash
git diff 862a73993 aa16b2f07 -- <path>
```

```bash
git show aa16b2f07:<path>
```

Never check the old branch out, and never copy a file across whole without reading it: every file
is adapted to the tip.

## The verdicts the maps use

- **PORT**: it parses or represents the v3 surface; it resolves types, names or keywords; it
  records on the model what the author wrote or what the binder resolved; it answers a question
  about a TYPE or a DECLARATION; it registers a diagnostic; it emits or lowers C#.
- **NO**: it decides whether a use of a value inside a body is allowed; it infers the Tier of a
  local; it decides whether a move becomes a clone; it tracks moved or lent state; it reads the
  body of one member to judge a call in another. Also anything whose only reader is such a rule.
- **PORT-WITHOUT**: a file that mixes both. The map names the members that stay behind.
- **UNSURE**: the map says what it would need to know.

## The files here

- `contract.md`: the rules every port task follows. Read it first.
- `map-A-model-binder.md`, `map-B-emitter.md`, `map-C-analysis-tests.md`: what the old branch
  changed, file by file, with a verdict for each. Written before any port.
- `inventory-A.md`, `inventory-B.md`, `inventory-C.md`: what of that was on the tip at `f3bf0e684`,
  what was missing, which old answer each missing piece reads, and a proposed cut into packets.
  Each opens with what has landed since.

## What the new check publishes

A port that used to ask the old body rules a question asks the check instead, through
`Ownership/OwnershipResults`, computed once per compiled program:

| The old code asked | It reads now |
|---|---|
| `LocalOwnership.For(...)`: a local's inferred ownership | `OwnershipResults.TierOf(local)` |
| `LocalOwnership.IsElided`, a `CloneExpression`'s pending fields: is this copy made | `OwnershipResults.RunsClone(clone)` |
| `ThisTiers.Required(member)`: a member's level on `this` | `OwnershipResults.Signatures.Of(member).Level` |
| `FlowGraphs.Shared.Reads`: what a member reads from context | `Signatures.Of(member).Reads` |

A task says which of these it may read. A port that needs an answer the check does not publish
stops and reports it; it does not rebuild the old rule.
