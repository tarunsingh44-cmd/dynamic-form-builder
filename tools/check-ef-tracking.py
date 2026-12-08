#!/usr/bin/env python3
"""
Refuses the EF Core tracking trap that cost Phase 7 three round trips.

THE TRAP
--------
Every entity in this engine gets its primary key in its constructor
(`BaseEntity.Id = Guid.NewGuid()`). That is deliberate — it lets a service set a
foreign key before SaveChanges — but it interacts badly with one thing:

    parent.Children.Add(new Child { ... });     // parent already tracked

When EF discovers a new child hanging off a TRACKED parent it has to decide
whether the child is an insert or an update, and it decides from whether the
primary key already has a value. Ours always does. EF concludes "this row
exists" and issues

    UPDATE children SET ... WHERE id = <a row that was never inserted>

which fails at runtime with:

    The database operation was expected to affect 1 row(s), but actually
    affected 0 row(s)

The cruel part is the asymmetry. If the parent is itself Added, everything
reachable from it is Added too and no guess is made — so "create and submit in
one go" works while "submit a saved draft" fails, and it looks like a mystery
rather than a bug.

THE RULE
--------
Child entities are added through their DbSet, never through a navigation:

    _db.SubmissionEvents.Add(new SubmissionEvent { SubmissionId = parent.Id, ... });

`DbSet.Add` has no heuristic. It marks the entity Added, full stop.

WHY THIS IS A SCRIPT AND NOT A TEST
-----------------------------------
It cannot be caught by compiling — both forms compile — and it cannot be caught
by this project's end-to-end suite, whose stand-in API is Node and never loads
EF Core at all. A grep is the only thing that sees it before a real server does.

    python3 tools/check-ef-tracking.py backend/src
"""

import re
import sys
from pathlib import Path

# someIdentifier.SomeNavigation.Add(  — a lower-camel receiver (a local or a
# parameter, i.e. an entity) followed by a PascalCase collection.
NAVIGATION_ADD = re.compile(
    r"\b(?P<receiver>[a-z][A-Za-z0-9_]*)\.(?P<nav>[A-Z][A-Za-z0-9_]*)\.Add(?:Range)?\s*\("
)

# Receivers that are not entities. `command.Parameters.Add` is ADO, not EF.
NOT_ENTITIES = {
    "command",
    "builder",
    "options",
    "services",
    "collection",
    "errors",
    "list",
    "result",
    "response",
    "headers",
    "claims",
    "parameters",
}


def scan(root: Path) -> list[str]:
    findings: list[str] = []

    for path in sorted(root.rglob("*.cs")):
        if "/obj/" in str(path) or "/bin/" in str(path):
            continue

        for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            stripped = line.strip()

            if stripped.startswith("//") or stripped.startswith("///"):
                continue

            match = NAVIGATION_ADD.search(line)

            if not match:
                continue

            if match.group("receiver") in NOT_ENTITIES:
                continue

            findings.append(
                f"{path}:{number}\n"
                f"    {stripped}\n"
                f"    Add through the DbSet instead, and set the foreign key explicitly.\n"
                f"    A new child on a tracked parent is guessed into Modified and "
                f"becomes an UPDATE of a row that does not exist."
            )

    return findings


def main() -> int:
    root = Path(sys.argv[1] if len(sys.argv) > 1 else "backend/src")

    if not root.exists():
        print(f"No such directory: {root}")
        return 2

    findings = scan(root)

    if findings:
        print(f"{len(findings)} navigation-add(s) found:\n")
        for finding in findings:
            print(finding + "\n")
        return 1

    print(f"OK  no child entity is added through a navigation under {root}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
