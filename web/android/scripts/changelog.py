"""Turns web/android/CHANGELOG.xml into Google Play "What's new" files and GitHub release notes.

CHANGELOG.xml holds one block per Play locale (<pt-BR>...</pt-BR>) with "- " bullets, at most 500 characters
(the Play Store limit). Usage: changelog.py <CHANGELOG.xml> <output dir>
  -> <output dir>/whatsnew/whatsnew-<locale>   (read by r0adkll/upload-google-play)
  -> <output dir>/release-notes.md              (pt-BR notes for the GitHub Release)
"""
import re
import sys
from pathlib import Path

LOCALES = ("pt-BR",)
LIMIT = 500


def main(source: Path, out: Path) -> None:
    text = source.read_text(encoding="utf-8")
    pattern = re.compile(r"<([A-Za-z0-9-]+)>\s*(.*?)\s*</\1>", re.DOTALL)
    blocks = pattern.findall(text)
    if tuple(locale for locale, _ in blocks) != LOCALES:
        raise SystemExit(f"CHANGELOG.xml must contain exactly these locale blocks, in order: {', '.join(LOCALES)}.")
    if pattern.sub("", text).strip():
        raise SystemExit("CHANGELOG.xml has content outside the locale blocks.")

    whatsnew = out / "whatsnew"
    whatsnew.mkdir(parents=True, exist_ok=True)
    for locale, raw in blocks:
        notes = raw.strip()
        if not notes:
            raise SystemExit(f"CHANGELOG.xml: {locale} is empty.")
        if len(notes) > LIMIT:
            raise SystemExit(f"CHANGELOG.xml: {locale} has {len(notes)} characters (Play Store limit: {LIMIT}).")
        bad = [line for line in notes.splitlines() if line.strip() and not line.startswith("- ")]
        if bad:
            raise SystemExit(f"CHANGELOG.xml: {locale} must contain only '- ' bullets (found: {bad[0]!r}).")
        (whatsnew / f"whatsnew-{locale}").write_text(notes + "\n", encoding="utf-8")
        if locale == "pt-BR":
            (out / "release-notes.md").write_text(notes + "\n", encoding="utf-8")
        print(f"{locale}: {len(notes)} characters")


if __name__ == "__main__":
    main(Path(sys.argv[1]), Path(sys.argv[2]))
