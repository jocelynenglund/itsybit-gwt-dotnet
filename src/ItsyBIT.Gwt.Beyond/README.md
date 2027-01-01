# gwt-beyond: what the code does that the plan doesn't ask for

A plan says what the app should do, one scenario at a time. Code often does a bit more: a refusal
somebody added on the way, a branch nobody talked about. `gwt-beyond` counts what runs for **only the
scenarios your plan has** and lists the slice code none of them reaches. Your own extra tests don't
count: they cover the code, but the plan never asked for it. Each line is a question: add it to the
plan, or take it out of the code. (The JavaScript twin is `gwt-beyond` in `itsybit-gwt`.)

```bash
dotnet tool install -g ItsyBIT.Gwt.Beyond
gwt-beyond --plan plan.json --project tests/Chores.Tests/Chores.Tests.csproj
```

```
3 scenarios in the plan, 3 with a test, 0 without.

Code no planned scenario reaches:

Refusals (1)
  src/Chores/ClaimChore.cs:14  return Decision.Conflict("Someone else has taken that one");
```

- **The plan** is Event Book's model JSON (☰ → Export… → JSON), or a GWT export or build book
  (what `GWT_EXPORT` writes). A book's raw event list (`.eventbook`) is refused.
- **Scenarios are matched** by chapter and title, ignoring case and extra spaces. A title that only
  one scenario has on each side matches even if the chapter is named differently, and is listed as
  such. Planned scenarios without a test, and tests that aren't in the plan, are listed too.
  Failing and pending planned scenarios are named.
- **A plan in more than one book:** give `--plan` once for each file. Two slices in different chapters
  can have a scenario with the same title. Then the chapter decides which is which, so name the
  chapters in your tests as the plan does.
- **Looked at** are the files your scenarios name as their slice (the export's `slice`), and the
  slices no scenario names: every static `Decide`, and every static `Project` that folds a list, in
  the projects your test project references. A slice that no planned scenario runs is listed as "the
  whole slice", and so is every refusal in it. HTTP endpoint code in those files
  (methods that take or give `HttpContext`, `IResult` and the like, and `Map…` handlers) is left
  out: no scenario can run it.
- **`--all`** also shows the small fallbacks (`?? null`, `: 0`). **`--json`** gives the whole report
  for another program; small fallbacks are in it, with `"kind": "small"`.
- **It only reports, unless you ask it to block.** Exit 0 whether or not anything is listed.
  `--fail-on refusals` exits 1 when a refusal is listed, `--fail-on all` also for other branches and
  whole slices; small fallbacks never block. What stops the build is marked as a failure: `✖`, and
  red in a terminal (not with `NO_COLOR`). Exit 2 always means it couldn't check: a wrong plan
  file, no planned scenario with a test, or tests that can't be built or run. Start with `refusals`: most apps
  have other branches listed from day one.
- The same code and plan give the same output, byte for byte.

## In your automatic tests

[examples/Chores](https://github.com/jocelynenglund/itsybit-gwt-dotnet/tree/main/examples/Chores) is a
small app with the plan check next to its tests: the tool manifest, a GitHub Actions job, what to tell
a coding agent, and how to start in an app that already exists. It shows an agent adding its own rule
with its own test, and the check stopping it.

## What the app needs

Its test project uses `ItsyBIT.Gwt`, and the .NET SDK can build it.
Nothing is added to the app: no package, no setting.

## How it works

It copies the repo (without `bin`, `obj`, `node_modules`, `.git`, `.claude`) to a temp folder and
does everything there, so your checkout is never written to. Everything else in the repo is copied, files
git ignores too (a `.env`, say), because your tests may need them. Only you can read the copy, and it is
deleted at the end, also when you stop the tool with Ctrl+C. The tests run twice: once to learn
which scenarios and slices there are, then once with a probe in front of every statement and every
arm (`?:`, `??`, `&&`, `||`, switch arms, lambdas) in the slice files. Tests run one at a time, and
a probe counts only while a planned scenario is the one running.

It places its own probes because coverage tools don't say enough. On one line each, with one side
never run:

| never ran                         | coverlet      | Microsoft `dotnet-coverage` | gwt-beyond |
|-----------------------------------|---------------|-----------------------------|------------|
| an arm of a switch expression     | counted only  | seen                        | seen       |
| one side of `?:`                  | counted only  | "partly"                    | seen       |
| the right side of `??`            | counted only  | "partly"                    | seen       |
| the right side of `||`            | counted only  | "partly"                    | seen       |
| a LINQ lambda that is never called | not seen     | seen                        | seen       |

"Counted only": the tool knows a branch on the line was missed, not which text it is.

## What it can't see

It knows which code ran, not whether the code is right. An empty list doesn't mean the code follows
the plan.

- **A rule that is missing from the code.** The plan says a done chore can't be claimed, the code
  never checks: there is no line to list. (A planned scenario for it would fail, and without one
  nothing shows it.)
- **A wrong rule that runs.** The plan means "at most 3 stars", the code says
  `if (command.Stars > 5) return Decision.Invalid("Too many stars");`. With scenarios for 2 and 9
  stars, every part of it runs.
- **An extra condition in a line that is needed anyway.** In
  `if (name == "" || name.Length > 40) return Decision.Invalid("Give it a short name");` the plan
  only asks for a name. A scenario with a good name runs the length check too, so the limit of 40
  isn't listed.
- **Choices with no code of their own:** an `if` without `else` that was always true; the null side
  of `?.`; one alternative of a pattern (`is Started or Reopened`); one of two stacked `case`
  labels.
- **Code outside the slice files:** shared folds and helpers in other files, stores, endpoints.
- **A slice with a method of another name.** One that no scenario names is found by `Decide` or
  `Project`; if your slices are called something else, it isn't looked at.
- **Inside an expression tree** (`Expression<Func<…>>`) no probe fits. Each such place is named on
  stderr, never passed over.
- **What runs while a scenario builds its Given events** counts as reached. Field initializers are
  not looked at.
