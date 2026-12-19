# Report Foundation review for the Perch demo

## What can be reused now

`report_foundation.styles.build_report_css()` already provides the common dark
theme, typography, surfaces, borders, and semantic color variables. The demo
uses those variables for responsive navigation, the video player, and the layout
gallery, feature descriptions, and the development notice. It embeds CSS into
the generated HTML and needs no frontend framework or external fonts.

The existing report index and showcase remain usable for CodeViz examples.
They do not need changes to build this Perch demo.

## Where the current showcase falls short

`index_page.render_index_page(showcase=...)` delegates to `showcase.render_showcase`.
That renderer currently assumes:

- Every featured item is a sandboxed report iframe with a report link.
- Navigation and section headings say Reports and Featured reports.
- Branding uses the Report Foundation badge.
- Project history and report resource sections are always present.
- The status passed to the index API appears inside collapsed build details.

This product demo needs a playable recording, full-size screenshot links with captions,
project artwork, suitable section labels, and a prominent development status.
Passing Perch content to the report showcase would not provide those behaviors.

## Recommended shared work after the demo review

Add an explicit project-page renderer alongside the report index if this layout
will serve more projects. Keep project descriptions, version labels, captions,
media paths, and development status in the consuming project.

The shared renderer should support project branding, optional navigation and
sections, a visible status notice, image galleries with alt text and captions,
and optional media sections. Validate
media URLs and escape project text as the index renderer already does for links.
Preserve the existing report renderer defaults and test them for compatibility.

For this review, `page.html` and `site.css` remain Perch-owned templates using
Report Foundation's existing public CSS API. This lets the design be reviewed
before adding a shared API or changing the Workbench site.

## Demo content and remaining publication work

The local HTML includes the shorter Demo 0.14.0 recording and two screenshots:
Borderlands 2 with its browser map, and six Football Head Coach 27 windows with
workspace tools. The development pause appears near the top and in a dedicated
status section, with a link to CodeViz examples in `stallworth-public`.

The live `/perch/` address currently serves the README through Jekyll. Before
deployment, confirm its configured Pages source and publish the generated
`index.html` and media there, or use a Pages artifact workflow. Do not assume
the repository's root or `docs` directory is the configured source.

The site includes the silent 81,004,580-byte recording, screenshots, and the Perch icon;
the older, larger recording stays local and ignored. Build into a fresh output directory for publication. The script creates
`.nojekyll` alongside the HTML. No media uploads, repository pushes, or deployment
are part of this local demo.

## Demo verification

Verified local Chrome playback of the selected recording (1920 x 1080, about
135 seconds), image loading, and no horizontal overflow at 1440px and 390px
widths. Verified all internal navigation and local media references in the
generated HTML and confirmed the copied recording matches the source.
The player uses native controls, a gallery screenshot as its poster, and
`preload="none"` so the recording loads when the visitor starts playback.
