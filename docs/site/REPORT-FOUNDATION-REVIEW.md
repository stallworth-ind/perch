# Report Foundation review for the Perch demo

## What can be reused now

`report_foundation.styles.build_report_css()` already provides the common dark
theme, typography, surfaces, borders, and semantic color variables. The demo
uses those variables for responsive navigation, the video player, the layout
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

A product demo needs a playable video, full-size screenshot links with captions,
project artwork, suitable section labels, and a prominent development status.
Passing Perch content to the report showcase would not provide those behaviors.

## Recommended shared work after the demo review

Add an explicit project-page renderer alongside the report index if this layout
will serve more projects. Keep project descriptions, version labels, captions,
media paths, and development status in the consuming project.

The shared renderer should support project branding, optional navigation and
sections, a visible status notice, image galleries with alt text and captions,
and native video with controls, an optional poster, and a fallback link. Validate
media URLs and escape project text as the index renderer already does for links.
Preserve the existing report renderer defaults and test them for compatibility.

For this review, `page.html` and `site.css` remain Perch-owned templates using
Report Foundation's existing public CSS API. This lets the design be reviewed
before adding a shared API or changing the Workbench site.

## Demo content and remaining publication work

The local HTML embeds the Demo 0.14.0 recording and two Demo 0.14.0 screenshots:
Borderlands 2 with its browser map, and six Football Head Coach 27 windows with
workspace tools. The development pause appears near the top and in a dedicated
status section, with a link to CodeViz examples in `stallworth-public`.

The live `/perch/` address currently serves the README through Jekyll. Before
deployment, confirm its configured Pages source and publish the generated
`index.html` and media there, or use a Pages artifact workflow. Do not assume
the repository's root or `docs` directory is the configured source.

The local preview includes the roughly 158 MB original video. For publication,
choose a video host, verify browser playback, and build with `--video-url` into
a fresh output directory. The script creates `.nojekyll` alongside the HTML.
No media uploads, repository pushes, or deployment are part of this local demo.

## Demo verification

Checked the generated page in installed Chrome at 1440px desktop and 390px phone
widths: no horizontal overflow, images load, internal navigation resolves, and
no page script errors occur. Local recording playback advances successfully;
the video reports 1920 x 1080 dimensions and a duration of about 184 seconds.
The player uses a still from the recording as its poster and does not autoplay.
The published video host will need its own playback check once selected.
