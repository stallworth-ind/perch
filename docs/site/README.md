# Perch demo page

This static page uses Report Foundation's shared theme and semantic colors.
Its content and media belong to Perch; no changes to the report showcase API
are required for this demo. The public address `https://stallworth-ind.github.io/perch/`
serves the README through Jekyll until the generated showcase is published and
selected as the Pages source.
See [the Report Foundation assessment](REPORT-FOUNDATION-REVIEW.md) for shared
renderer needs and the publication work remaining.

## Local preview

Install the sibling Report Foundation checkout in the Python environment:

```powershell
python -m pip install -e ../report-foundation
python docs/site/build_site.py
python -m http.server 8014 --directory .artifacts/perch-site
```

Open `http://localhost:8014`. The build includes the shorter Demo 0.14.0 recording, workspace screenshots,
and the Perch icon. Output is generated under `.artifacts/perch-site`; do not commit
that directory. The selected recording is
`docs/images/demo-0.14.0/Perch-Desktop-Demo-0.14.0.mp4`
(81,004,580 bytes, no audio track). Earlier recordings are excluded from the site
and ignored by Git.
Use `--video path/to/recording.mp4` to select a different MP4 under 100 MB.
The player waits for user interaction before loading the recording and uses
the first gallery screenshot as its poster.

The default gallery uses the two Demo 0.14.0 screenshots in
`docs/images/demo-0.14.0`: Borderlands 2 and Football Head Coach 27.
Override them by repeating `--screenshot`:

```powershell
python docs/site/build_site.py --screenshot docs/images/demo-0.14.0/perch-demo-0.14.0-borderlands2.png --screenshot docs/images/demo-0.14.0/perch-demo-0.14.0-fhc27.png
```

The default build supplies descriptive captions for both layouts. Explicit
screenshot arguments use numbered Demo 0.14.0 layout captions.

## Preparing publication

Build the video and screenshot showcase into a fresh output directory:

```powershell
python docs/site/build_site.py --output .artifacts/perch-publish
```

Only the generated page, icon, recording, screenshots, and `.nojekyll` belong in
the Pages artifact. The updated `perch-pipeline` job can generate this site and
publish it to `gh-pages` when `PUBLISH_SITE` is checked. It adds a public
`build.json` with the source tag and commit revisions. The site builder itself
does not deploy anything. No separate video host is required.

The existing Jenkins job must first be updated from the Pipelines job template;
committing that template alone does not reconfigure Jenkins. See the
[Perch Jenkins setup](https://github.com/stallworth-ind/pipelines/blob/main/jenkins/jobs/perch-windows-agent.md#publish-the-demo-website-from-jenkins)
for parameters, credentials, and publication steps. After the first publication,
configure Perch **Settings > Pages** to deploy from `gh-pages`, `/ (root)`.

The page prominently states that further Perch development is on hold until
CodeViz supports additional languages and links to the existing CodeViz examples
in `stallworth-public`. The demo post is deferred to December 19, 2026.
