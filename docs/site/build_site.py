"""Build Perch's static demo page with Report Foundation's shared theme.

Run from any directory. Output defaults to .artifacts/perch-site in this checkout.
"""
from __future__ import annotations

import argparse
from html import escape
from pathlib import Path
import shutil
from urllib.parse import quote

from report_foundation.styles import build_report_css


ROOT = Path(__file__).resolve().parents[2]
SOURCE = Path(__file__).resolve().parent


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / ".artifacts/perch-site")
    parser.add_argument("--video", type=Path,
                        default=ROOT / "docs/images/demo-0.14.0/Perch-Desktop-Demo-0.14.0.mp4",
                        help="Local MP4 recording to include in the showcase.")
    parser.add_argument("--screenshot", type=Path, action="append", default=[],
                        help="Layout screenshot to include; repeat for multiple images.")
    args = parser.parse_args()
    if not args.video.is_file() or args.video.suffix.lower() != ".mp4":
        parser.error(f"Video must be an existing MP4: {args.video}")
    if args.video.stat().st_size >= 100_000_000:
        parser.error("Video must be smaller than 100 MB for this repository's showcase.")
    screenshots = [(path.resolve(), f"Demo 0.14.0 workspace layout {index}")
                   for index, path in enumerate(args.screenshot, 1)]
    if not screenshots:
        screenshots = [
            (ROOT / "docs/images/demo-0.14.0/perch-demo-0.14.0-borderlands2.png",
             "Demo 0.14.0: Borderlands 2 alongside its browser map, with MyTunes, Roost diagnostics, and a timer below."),
            (ROOT / "docs/images/demo-0.14.0/perch-demo-0.14.0-fhc27.png",
             "Demo 0.14.0: six Football Head Coach 27 windows above MyTunes, Roost's Terminal tab, and Notepad."),
        ]
    for path, _ in screenshots:
        if not path.is_file() or path.suffix.lower() not in {".png", ".jpg", ".jpeg", ".webp"}:
            parser.error(f"Screenshot must be an existing PNG, JPEG, or WebP image: {path}")

    output = args.output.resolve()
    media = output / "media"
    media.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(args.video, media / "perch-demo-0.14.0.mp4")
    # The gallery's first layout also provides a lightweight player preview.
    poster = f"media/layout-1{screenshots[0][0].suffix.lower()}"
    (media / "demo-poster.jpg").unlink(missing_ok=True)
    shutil.copyfile(ROOT / "WorkspaceHost/Assets/perch.png", media / "perch.png")
    figures = []
    for index, (path, caption) in enumerate(screenshots, 1):
        name = f"layout-{index}{path.suffix.lower()}"
        shutil.copyfile(path, media / name)
        figures.append(f'<figure><a href="media/{quote(name)}"><img src="media/{quote(name)}" '
                       f'alt="{escape(caption, quote=True)}" loading="lazy"></a>'
                       f'<figcaption>{escape(caption)}</figcaption></figure>')
    gallery = ('<section id="layouts" aria-labelledby="layouts-title"><h2 id="layouts-title">'
               'Your apps. Your layout.</h2>'
               + '<div class="layouts">' + ''.join(figures) + '</div></section>') if figures else ""
    template = (SOURCE / "page.html").read_text(encoding="utf-8")
    css = build_report_css(extra_css=(SOURCE / "site.css").read_text(encoding="utf-8"))
    page = template.replace("{{css}}", css)
    page = page.replace("{{poster}}", poster)
    page = page.replace("{{gallery}}", gallery)
    (output / "index.html").write_text(page, encoding="utf-8")
    (output / ".nojekyll").touch()
    print(f"Built {output / 'index.html'}")


if __name__ == "__main__":
    main()
