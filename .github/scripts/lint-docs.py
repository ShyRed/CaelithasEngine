"""Doc sizes and line endings, for ci.yml's lfs-assets job (docs/design/ci-pipeline.md, "Docs lint").

    python3 .github/scripts/lint-docs.py [changed paths...]

- A doc (Markdown under docs/ or at the repository root) over 16 KiB fails, unless OVER_16_KIB lists it with its
  issue. A listed doc that is back under 16 KiB, or gone, fails too, so the list stays true. GLOSSARY.md is exempt
  (AGENTS.md, "Docs discipline"). A changed doc over 12 KiB warns.
- A committed text file with CRLF or mixed line endings fails, unless .gitattributes marks it -text.

Reads what git has committed or staged, never the working tree, so a Windows checkout's autocrlf cannot hide a slip.
"""

import subprocess
import sys

WARN = 12 * 1024
FAIL = 16 * 1024
EXEMPT = {"GLOSSARY.md"}
SELF = ".github/scripts/lint-docs.py"

# Docs on main already over 16 KiB, each with the issue that splits it. Remove a row in the change that splits its doc.
OVER_16_KIB = {
    "docs/README.md": 225,
    "docs/plans/m3-slices.md": 226,
}


def annotate(level: str, path: str, message: str) -> None:
    """A GitHub annotation, escaped as its workflow commands require."""
    path = path.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A").replace(":", "%3A").replace(",", "%2C")
    message = message.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")
    print(f"::{level} file={path}::{message}")


def git(*args: str) -> bytes:
    # Case-sensitive attribute matching, as on Linux CI, even on a Windows checkout.
    command = ["git", "-c", "core.quotepath=off", "-c", "core.ignorecase=false", *args]
    return subprocess.run(command, check=True, capture_output=True).stdout


def is_doc(path: str) -> bool:
    return path.endswith(".md") and path not in EXEMPT and (path.startswith("docs/") or "/" not in path)


def main(changed: set[str]) -> int:
    errors = 0

    seen = set()
    sizes = git("ls-files", "-z", "--format=%(objectsize)\t%(path)", "--", "*.md")
    for entry in sizes.decode(errors="replace").split("\0"):
        if not entry:
            continue
        size_text, path = entry.split("\t", 1)
        if not is_doc(path):
            continue
        size = int(size_text)
        seen.add(path)
        issue = OVER_16_KIB.get(path)
        if size > FAIL and issue is None:
            message = f"{path} is {size / 1024:.1f} KiB, over 16 KiB: split it (AGENTS.md, Docs discipline)."
            annotate("error", path, message)
            errors += 1
        elif size <= FAIL and issue is not None:
            annotate("error", SELF, f"{path} is back under 16 KiB: remove its row for #{issue}.")
            errors += 1
        elif size > WARN and path in changed and issue is None:
            message = f"{path} is {size / 1024:.1f} KiB, over the 12 KiB aim (AGENTS.md, Docs discipline)."
            annotate("warning", path, message)

    for path, issue in OVER_16_KIB.items():
        if path not in seen:
            annotate("error", SELF, f"{path} is gone: remove its row for #{issue}.")
            errors += 1

    # The index's line endings are the committed ones; eolattr is the file's text and eol attributes, such as "-text".
    endings = git("ls-files", "-z", "--format=%(eolinfo:index)\t%(eolattr)\t%(path)")
    for entry in endings.decode(errors="replace").split("\0"):
        if not entry:
            continue
        eol, attr, path = entry.split("\t", 2)
        if eol in ("crlf", "mixed") and "-text" not in attr.split():
            kind = "CRLF" if eol == "crlf" else "mixed"
            message = (
                f"{path} is committed with {kind} line endings: commit it with LF (git add --renormalize), "
                "or mark it -text in .gitattributes."
            )
            annotate("error", path, message)
            errors += 1

    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main(set(sys.argv[1:])))
