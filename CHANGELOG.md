# QuickLook-Next Changelog

> The English changelog.
>
> - **5.x** — this fork's current line — is described in full below.
> - **4.x** notes are kept verbatim from upstream QuickLook, which this fork is based on.
> - **3.x and earlier** get one line per release here (closely related releases share a line); their
>   detailed notes are kept in [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md).

## QuickLook-Next 7.7.1

- Coalesce rapid Explorer selection requests and bound the time spent waiting for responses.
- Release idle preview caches and limit image, PDF, Office and WebView2 retention under memory pressure.
- After a low-memory idle restart, defer window creation and plugin discovery until the first preview. Load the built-in video plugin on demand.
- Cancel superseded image and document loads during rapid switching and keep the previous frame visible until the next image is ready.

## QuickLook-Next 7.7.0

- Keep previews centered on the current monitor when switching between file types.
- Scan folders in one pass, process subtrees in parallel on fixed drives and avoid traversing directory links.
- Reduce temporary allocations for large text, logs and CSV previews. Preserve UTF-16 surrogate pairs when truncating long lines.
- Read JPEG dimensions from headers and fall back to the existing decoder when needed.

## QuickLook-Next 7.6.1

- Fix false truncation warnings for JPEGs with large trailers, including photos from some Honor phones.
- Check JPEG integrity in the background, cancel stale checks on file switches and ignore end markers from embedded EXIF thumbnails.

## QuickLook-Next 7.6.0

- Improve middle-click lookup in large Explorer folders and cancel superseded preview, search and document loading tasks.
- Make selected PDF thumbnails easier to see and improve Word outline tracking, Excel merged cells, PowerPoint images, CSV search and archive filtering.
- Coordinate image, PDF and Office caches and improve idle cleanup and WebView2 resource handling.
- Overlap plugin discovery with tray initialization and refit Word and PDF windows when moving between monitors.

## QuickLook-Next 7.2.8

- Fixed native memory and COM reference leaks when looking up file names, reading Explorer and desktop selections, and resolving shortcuts.

## QuickLook-Next 7.2.7

- **Middle-click preview:** fixed file matching for items in the same folder that share a name when extensions are hidden.

## QuickLook-Next 7.2.6

- **Archive preview:** aligned the search and information bars, moved the search buttons to the right edge, and removed the outer gap around supported embedded previews such as Word.
- **Spreadsheet preview:** corrected how Excel theme colors are resolved, fixing cells that incorrectly appeared black.

## QuickLook-Next 7.2.5

- **Video preview:** the playback bar shows elapsed time and total duration together, for example "00:00/12:00".

## QuickLook-Next 7.2.4

- **Image framing:** standard-aspect images keep their proportions and fill a window sized to the image. Small images open at a more readable scale.
- **Image switching:** the incoming image fits the final viewport, and the window re-centers on its current display. Only manual resizing sets a custom window size.
- **Long images:** vertical and horizontal images open at the center of their scrollable range.


## QuickLook-Next 7.2.3

- **Word preview:** a docked, resizable table of contents opens alongside the document, follows the app backdrop, and highlights the current section.
- **Reading area:** the default width follows the portrait A4 ratio. Word paragraph alignment, spacing, and indentation follow the document and its styles. The floating scrollbar leaves the full reading width available.
- **First display:** Word loads offscreen and shows the document and navigation together, avoiding the black frame seen while opening a preview.


## QuickLook-Next 7.2.2

- **Word preview:** the navigation sidebar includes nested headings from Word outline levels and inherited styles. Numbered headings retain their hierarchy, and TOC rows that link to the same heading share one sidebar entry.
- **Archive preview:** search skips full-path normalization when file names already match and cancels obsolete result-tree work sooner.
- **Developer tooling:** the preview benchmark reports P50 and P95 for repeated switches, including the show phase and content readiness.


## QuickLook-Next 7.2.1

### Stable release summary

- **Office preview overhaul:** this release consolidates all changes from `7.2.1-Beta-4` through
  `7.2.1-Beta-22`, covering Word charts, Excel drawings and charts, PowerPoint shapes, SmartArt
  fallback and consistent failure pages.
- **Broader Office chart coverage:** combo charts, secondary axes, scatter, bubble, radar and
  doughnut charts, trendlines, legend positions, data labels and per-point formatting are now
  rendered from the document's cached data.
- **Closer Excel drawing fidelity:** picture crops, rich text, shape fills, dashed outlines and
  shadows follow the document, while frozen panes and formula display are more reliable.
- **More stable images and animations:** JPEG, PNG, BMP, TIFF and AVIF files receive integrity
  checks and explicit error feedback; APNG, GIF, WebP, ANI and SVGA loading and animation
  lifecycles are more dependable.
- **Archive preview improvements:** special paths, nested archives, search, list/icon layouts,
  preview handoff and detached previews are more stable.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 554 automated tests,
  the runtime footprint check and installer generation passed.

### Charts, drawing objects and SmartArt fallback

- **More chart types:** bubble and radar charts are rendered from the cached chart data, with
  bubble magnitude, dual numeric axes, axis titles, legends and gridlines.
- **Closer Office chart details:** legends now honour top, left, right, overlay and hidden states;
  pies retain their first-slice angle and per-slice explosion; doughnuts retain their hole size,
  per-slice explosion and chart background colour.
- **Visible trendlines:** linear, exponential, logarithmic, power, polynomial and moving-average
  trends are drawn with their authored colours and forward/backward ranges.
- **Richer Excel drawing objects:** picture crops no longer stretch the cropped content; text boxes
  retain per-run bold, italic, underline, size, colour, font, paragraph alignment and line breaks;
  shapes support fills, dashed outlines and shadows.
- **Readable SmartArt fallback:** precomputed SmartArt drawings remain the primary path. When that
  part is unavailable, node text from `diagramData` is shown as responsive cards instead of becoming
  blank or a placeholder.
- **Clearer worksheet heading:** the displayed range is separated from the populated row count, for
  example `rows 1–50 · 8 populated rows`.
- **Test files expanded:** `formats.xlsx` now covers crops, rich text, shadows, pie angles,
  explosion, left legends and a scatter trendline; `advanced-charts.xlsx` and
  `smartart-data-fallback.pptx` are new.
## QuickLook-Next 7.2.1-Beta-21

### Exact file names on Office failure pages

- **Office failures now identify the file:** Excel, Word and PowerPoint pages show the failing file
  name in the heading while keeping the full local path private.
- **Long file names remain readable:** the centered heading can wrap without overflowing the preview.
- **The formatted workbook test file is valid again:** its worksheet declares the drawing relationship
  namespace and its package includes content types for drawings, charts and pictures.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 550 automated tests and the
  runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-20

### Richer chart labels and transformed worksheet drawings

- **Chart data labels now preserve the authored content:** value, category, series and percentage
  labels can be combined with the document's separator instead of showing only a raw value.
- **Data-label placement is honoured:** inside, centre, outside, base and per-chart-type positions are
  rendered for column, bar, line, area, pie and scatter charts.
- **Individual point labels are supported:** a point can use its own number format or custom text, and
  hidden labels stay hidden.
- **Chart numbers follow Office formats:** axes and labels now honour thousands separators, fixed
  decimals, percentages, currency symbols, scientific notation and common date/time formats.
- **Secondary axes reserve room for their labels:** formatted right-hand scales no longer collide with
  the chart edge.
- **Excel drawings keep their transforms:** rotation, horizontal/vertical flips, hidden objects and
  drawing order are applied to worksheet pictures, text boxes and charts.
- **Test workbook expanded:** it now covers formatted pie and scatter labels, a formatted secondary
  axis, and a rotated, mirrored worksheet text box.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 549 automated tests and the
  runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-19

### Anchored worksheet objects and secondary chart axes

- **Excel drawings now follow their worksheet anchors:** pictures, text boxes and charts are positioned
  from their `twoCellAnchor`, `oneCellAnchor` or `absoluteAnchor` coordinates instead of being collected
  above the table.
- **Column widths, row heights and hidden cells are respected:** anchor offsets are converted from EMU
  to preview pixels using the workbook's own layout, so objects no longer drift when columns or rows
  differ in size.
- **Blank rows and columns expand for anchored objects:** the preview adds only enough worksheet space
  to contain a drawing that is anchored beyond the last populated cell.
- **Combination charts support a secondary value axis:** plot groups are mapped through their `axId`
  values, allowing a target or percentage series to use the right-hand scale independently.
- **Fixed chart scales are honoured:** explicit axis minimum and maximum values in the chart part now
  override the automatic range.
- **Test workbook updated:** the stacked chart in `formats.xlsx` now places its target line on a secondary
  axis with fixed 0–50 bounds.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 546 automated tests passed.

## QuickLook-Next 7.2.1-Beta-18

### Word charts and advanced Excel chart types

- **Word embedded charts now render:** chart parts referenced from a DOCX drawing are converted by the
  same Office chart renderer used by PowerPoint and Excel instead of appearing as an empty drawing.
- **Combination and stacked charts are supported:** bar and column charts can combine clustered,
  stacked or percentage-stacked groups with line overlays while keeping the authored series order
  and colours.
- **Scatter charts use numeric axes:** x/y series render their markers and connecting lines on separate
  numeric axes instead of being treated as category data.
- **Axis titles are preserved:** category, value and scatter-axis titles are shown alongside the existing
  chart title, value labels and legend.
- **Test files cover the new paths:** `chart.docx` exercises a Word chart, while `formats.xlsx` now also
  includes a stacked chart with a target line and a scatter chart.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 545 automated tests passed.

## QuickLook-Next 7.2.1-Beta-17

### Worksheet drawing objects and richer charts

- **Embedded worksheet pictures now appear in the preview:** images stored in an Excel drawing part are
  extracted through the preview's virtual host instead of being silently omitted.
- **Worksheet text boxes remain readable:** text stored as a drawing shape is shown in the same object
  gallery as pictures and charts.
- **Excel charts are rendered from cached workbook data:** the preview no longer stops at the cell grid
  when a worksheet contains a chart.
- **Office now shares one chart renderer:** column, horizontal bar, line, area, pie and doughnut charts use
  consistent geometry, colours, labels and legends across PowerPoint and Excel.
- **Per-point colours and chart titles are preserved:** pie slices and other data points keep their authored
  colours, and common chart titles and value labels remain visible.
- **The desktop test workbook is expanded:** `formats.xlsx` now includes an embedded picture, a text box and
  a two-slice pie chart with explicit colours and labels.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 541 automated tests and the
  runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-16

### Excel styles, hidden content and frozen panes

- **Workbook typography and colours are preserved:** font family, size, bold, italic, underline,
  strike-through, text colour, solid or gradient fills and theme tints now follow the cell styles.
- **Cell borders and alignment survive preview:** all four border sides, horizontal and vertical
  alignment, indentation and row-level or column-level defaults are rendered instead of discarded.
- **Hidden content and worksheet gridlines are respected:** hidden rows no longer appear, and the
  workbook setting for showing or hiding gridlines is applied.
- **Frozen panes remain visible while scrolling:** frozen rows and columns become sticky headers
  and cells, matching the navigation users expect from Excel.
- **The formatted test workbook is expanded:** it now covers rich fonts and fills, coloured borders,
  default row and column styles, hidden rows and columns, gridlines and frozen panes.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 537 automated tests and
  the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-15

### Excel layout and number formatting

- **Worksheet column widths and row heights are preserved:** the preview no longer squeezes every
  cell into the same automatic width, and hidden columns stay hidden.
- **Explicit text wrapping now follows the workbook:** wrapped cells keep their text inside the
  authored column instead of stretching the whole table horizontally.
- **Common Excel number formats are readable:** percentages, currency, thousands separators,
  fixed decimals and scientific notation use the workbook's formatting settings.
- **Numeric cells align like a spreadsheet:** numbers and calculated formula values are right-aligned,
  while text remains left-aligned unless the workbook asks for another alignment.
- **The formatted test workbook is expanded:** it now covers column widths, row heights, hidden
  columns, text wrapping, percentages and a custom yuan currency format.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 537 automated tests and
  the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-14

### Stable Office errors and richer spreadsheets

- **Office routing is deterministic from the first preview:** damaged Word, Excel and PowerPoint
  files can no longer be claimed by the plain-text viewer while the Office viewer is still loading.
  The dedicated Office failure page now appears consistently instead of alternating with raw text.
- **Every Office failure uses the same opaque, centered surface:** Protected View and WebView2
  initialization failures now follow the same light failure style as damaged documents.
- **Failure explanations are concise and actionable:** missing package parts remain identifiable,
  while permission, malformed-content and general read failures avoid exposing parser internals.
- **Excel formatting is preserved better:** merged cells keep their visible spans, formulas are shown
  beside their calculated values, and date, time and boolean values use readable spreadsheet text.
- **The desktop test set adds a formatted workbook:** it covers merged cells, formulas, dates,
  booleans, escaped text and multiple failure cases.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 537 automated tests and
  the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-13

### Complete Office failure recovery

- **Excel failures now use the normal recovery path:** an unreadable workbook is marked as a failed
  render instead of looking like a successfully rendered error page. It receives the same cleanup,
  retry and fallback handling as Word and PowerPoint.
- **Failed workbooks are never cached:** reopening a damaged XLSX retries the file, so repairing or
  replacing it takes effect immediately.
- **The final native-preview fallback is theme-independent:** when neither the built-in renderer nor
  a native Office preview can open a file, the message now uses an opaque white, centered surface.
- **All three Office formats have boundary coverage:** automated tests now cover missing main parts,
  damaged packages and truncated DOCX, PPTX and XLSX files.
- **Excel test set expanded:** the desktop test folder now includes valid, missing-part and truncated
  XLSX samples alongside the damaged workbook.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 527 automated tests and
  the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-12

### Consistent Office failure pages

- **Office failures no longer alternate between black and white:** every built-in failure page now
  uses an explicit, opaque light background. This prevents WebView2's transparent surface from
  appearing black on some window configurations.
- **Failure messages are centered:** the heading and explanation are vertically and horizontally
  centered instead of being pinned to the upper-left corner.
- **Messages are shorter and safer:** missing Word or PowerPoint package parts show one concise
  title and one specific reason. Caller-supplied text is HTML-encoded.
- **Workbook failures use the same design:** damaged or unsupported XLSX files no longer use a
  separate one-off error layout.
- **Excel regression sample added:** the desktop Office test set now includes `damaged.xlsx`.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 516 automated tests and
  the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-11

### Better Office failure recovery

- **PowerPoint fallback now works for damaged decks:** a self-rendered parse failure is
  reported to the panel instead of being treated as a successful error page. The native
  PowerPoint preview handler is therefore reached when the built-in renderer cannot read
  the presentation.
- **Failed Office renders do not poison the cache:** damaged documents are retried on the
  next preview rather than reusing the same error page for the rest of the session.
- **Partial picture output is cleaned up:** a conversion that fails after writing some
  images hands that temporary folder back to the panel for disposal.
- **Missing pictures are isolated:** a Word document or PowerPoint slide with a missing
  embedded image still renders its text and other content.
- **Oversized embedded pictures are bounded:** source image bytes are limited to 64 MB
  before decoding, with a streaming check for dishonest package metadata. One pathological
  image is skipped instead of consuming unbounded memory.
- **Panel construction failures are contained:** if an Office panel cannot be created at
  all, the preview shows a clear file-level message and writes the technical details to
  the diagnostic log instead of exposing a raw exception.
- **Office test set added:** the desktop test folder now includes valid, missing-resource,
  damaged and truncated DOCX/PPTX samples.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 511 automated
  tests and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-10

### More resilient archive browsing

- **Unusual archive names no longer break the listing:** paths inside ZIP, TAR and
  other archives are parsed with archive rules instead of Windows file-system rules.
  Empty segments, `.` segments and characters such as `:`, `?` or `*` in one entry
  can no longer hide the rest of the archive.
- **Malformed path collisions are contained:** duplicate paths and archives that
  declare both a file and a folder at the same path keep the first valid object and
  continue listing unrelated entries.
- **Unknown entry sizes are handled safely:** missing or negative size metadata no
  longer becomes a false oversized-file result. The existing streaming 512 MB limit
  still protects extraction.
- **Nested archives keep their identity:** an extracted archive keeps its original
  supported extension, allowing the normal Archive Viewer to open the next level.
- **Failure feedback is consistent:** archive discovery errors wrap cleanly in the
  loading surface, individual extraction failures show their actual reason, and a
  detached preview that fails after opening reports the failure in the archive panel
  instead of closing silently or showing a blocking message box.
- **Archive test set added:** the desktop test folder now includes normal, nested,
  duplicate-path, unusual-name, deep-tree, damaged, truncated and zero-byte-entry ZIPs.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 505 automated
  tests and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-9

### Broader image-container validation

- **JPEG header damage is found before decoding:** metadata segments such as EXIF and ICC
  profiles are checked against the file boundary. Progressive JPEG files keep their normal
  path because only the bounded header structure is inspected.
- **Zero-byte images fail clearly:** an empty image file now reports that it is incomplete
  instead of waiting for a decoder or load timeout.
- **Wrong file types are identified:** common image extensions are checked against their
  signatures, so PNG content named as a JPEG, for example, gets a type-mismatch message.
- **Classic and Big TIFF receive bounded validation:** the byte order, first IFD offset and
  declared entry table must fit inside the file. Valid image data is still left to the decoder.
- **AVIF, HEIC and HEIF containers are checked safely:** ISO-BMFF box lengths and file-type
  brands are validated with bounded reads. Clearly truncated boxes fail before decoding,
  while unusual but plausible files are left to the mature decoder.
- **No additional decode pass:** the inspection reads only signatures, segment headers and
  bounded metadata regions.
- **More failure samples:** the desktop test set now includes truncated TIFF and AVIF files,
  an empty PNG, a PNG using a JPEG extension, and a valid TIFF control.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 501 automated tests
  and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-8

### Calmer error surfaces and faster damaged-image feedback

- **Image errors now use one visual layer:** the separate dark error card, border and warning
  icon have been removed. Failure text is centered directly over the existing Acrylic surface,
  matching the SVG failure presentation.
- **Truncated PNG and APNG files are recognized first:** chunk boundaries are checked and a
  missing `IEND` chunk is reported before the decoder can leave the preview blank.
- **Truncated JPEG files fail quickly:** a JPEG with no end-of-image marker near the end of the
  file reports that the image is incomplete instead of waiting for the generic timeout.
- **Truncated BMP files fail quickly:** a BMP whose header declares more data than the file
  contains is rejected with the same clear reason.
- **Healthy images keep the existing decode path:** container inspection reads only small
  headers or a bounded tail and does not decode the image a second time. Other formats are
  left to their existing animation or image decoder paths.
- **More failure samples:** the desktop test set now includes deliberately truncated JPEG,
  PNG and BMP files.
- **Validation:** Release build completed with 0 warnings and 0 errors; all 491 automated tests
  and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-7

### Visible image failures and safer WebP animation

- **Failed image previews no longer look empty:** when a decoder returns no initial
  frame, the preview shows an error card with the file name, a plain-language reason,
  a recovery hint, and any useful decoder detail.
- **Damaged APNG files fail visibly:** a truncated APNG now immediately reports that
  the image data could not be decoded instead of leaving the preview background blank.
- **Slow loads remain recoverable:** if decoding takes longer than the existing wait
  period, the panel reports that loading did not finish; a later successful frame
  automatically replaces the message with the image.
- **Normal animated images are unaffected:** formats that produce their first picture
  through an animation frame are not mistaken for failures.
- **Animated WebP uses the shared frame scheduler:** animation now follows the same
  cancellable preview lifecycle as GIF and APNG instead of owning a background playback
  thread with multiple live GDI bitmaps.
- **WebP timing and damaged frames are contained:** missing, invalid, and extreme frame
  delays are bounded, while a failed animation frame leaves the current picture intact
  and falls back to the static decoder when available.
- **WebP test files added:** the desktop test set now includes animated, static, and
  truncated WebP samples.
- **Unchanged interface outside the error state:** this beta only adds failure feedback
  to the existing image preview surface.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  482 automated tests and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-6

### Safer APNG detection and static fallback

- **Truncated APNG files no longer interrupt preview creation:** chunk lengths, names and
  CRCs are checked against the file boundary before they are read or skipped.
- **Static PNG and damaged APNG files fall back cleanly:** animation decoding failures now
  switch to the regular static-image provider instead of leaving an empty preview or
  allowing provider construction to fail.
- **File access errors are contained:** a PNG that cannot be opened or probed now follows
  the same static fallback path instead of escaping as an unhandled preview exception.
- **Expanded test files:** the desktop test set now includes an animated APNG, a deliberately
  truncated APNG and a static PNG control file.
- **Unchanged interface:** this beta only changes APNG detection and fallback behaviour.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  475 automated tests and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-5

### More tolerant GIF previews

- **GIFs without timing metadata still animate:** files that omit the optional frame-delay
  or loop-count extensions now use a safe default frame duration and indefinite playback
  instead of failing during provider setup.
- **Invalid timing values are bounded:** zero, truncated and extreme delays are normalized
  to values the preview thread can schedule safely.
- **No lingering file handle during animation detection:** the initial animation probe now
  disposes both its image and stream immediately, so the real decoder can reopen the file
  with the intended sharing flags.
- **Graceful static or malformed fallback:** single-frame GIFs and files Windows cannot
  animate fall back to the static image provider instead of leaving an empty preview.
- **Unchanged interface:** this beta only changes GIF parsing and fallback behaviour.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  471 automated tests and the runtime footprint check passed.

## QuickLook-Next 7.2.1-Beta-4

### Stable Windows lifecycle and native animated-cursor previews

- **Safer shutdown and sign-out:** monitor geometry no longer initializes WinForms
  `Screen`, whose hidden system-event window could fail while Windows was shutting
  down. Display changes now use the viewer's window messages and direct User32
  monitor queries.
- **Animated cursors preview correctly:** `.ani` files are read as native RIFF/ACON
  containers, including their icon frames and frame timing, instead of being sent
  to an image decoder that does not support ANI. Static `.cur` files retain a Shell
  icon fallback.
- **Damaged cursor files fail quietly:** truncated containers and unreadable frames
  are rejected without replacing a valid preview or flooding the diagnostic log
  with decoder errors.
- **Unchanged interface:** this beta only changes lifecycle and cursor handling.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  467 automated tests and the runtime footprint check passed.

## QuickLook-Next 7.2.0

### More reliable preview positioning and faster visual feedback

7.2.0 fixes desktop routing for files with the same display name and tightens PDF,
image and initial-window rendering without changing the existing preview workflow.

- **Same-name desktop previews work again:** middle-clicking a desktop file remains
  reliable when Explorer hides extensions and a PDF and DOCX share the same display
  name. The desktop shell view now resolves the item at the clicked icon position,
  with a short bounded retry for Explorer's transient startup state.
- **PDF pages use the available reading area:** page and thumbnail-rail sizing are
  calculated separately, so A2, A4 and portrait pages fit the right-hand viewer
  without the rail shrinking the page or leaving unnecessary margins. The thumbnail
  rail stays at its intended width, and the first rendered page is fitted again
  after the final layout pass.
- **Common previews reveal less loading UI:** the preview window stays off-screen
  until its content has supplied a usable size, and the spinner waits 300 ms before
  appearing. Fast local previews now open without the placeholder surface or a
  spinner flash, while genuinely slow files still show progress.
- **Transparent images show the real backdrop:** the image panel no longer paints an
  opaque checkerboard behind transparent PNGs, so their transparency correctly
  reveals the Acrylic preview surface.
- **Version labels are clearer:** the tray menu displays the application version
  with an uppercase `V`, matching the rest of the interface.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  457 automated tests and the runtime footprint check passed.

## QuickLook-Next 7.1.3

### Better previews for ultra-thin images

7.1.3 makes very wide and very tall image strips open at a useful size instead of
placing a tiny picture inside an oversized or minimum-width window.

- **Readable strip previews:** the short edge grows to a comfortable readable size,
  while the window keeps the image's aspect ratio whenever the full strip fits.
- **No unnecessary empty area:** small horizontal strips no longer request a
  full-width, very shallow window; narrow vertical strips are no longer stretched
  to the viewer's minimum width with large empty sides. Preview content now
  stretches to the full available window area instead of retaining its measured width,
  and automatic fitting may exceed the normal manual zoom cap when a tiny source must
  be enlarged to fill the short edge.
- **Smarter wheel behaviour:** the ordinary wheel scrolls only when the long axis
  actually overflows. A fully visible strip can still be zoomed normally, while
  Ctrl+wheel continues to zoom long images at any time.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  449 automated tests and the runtime footprint check passed.

## QuickLook-Next 7.1.2

### Clearer Acrylic preview backdrop

7.1.2 lowers the tint strength of the default Acrylic preview window so the wallpaper's
colour and light are more visible while the frosted blur, title bar and preview layout
remain unchanged.

- **Clearer default Acrylic:** the WCA tint strength for Acrylic and Acrylic 11 is
  reduced from 0.4 to 0.3, cutting about one quarter of the tint overlay.
- **Same interface hierarchy:** the title-bar gradient, content surfaces, text colours
  and every other backdrop mode are unchanged.
- **Validation:** local light-theme and dark-theme previews passed; Release build
  completed with 0 warnings and 0 errors; all 444 automated tests passed.

## QuickLook-Next 7.1.1

### Dependency refresh and preview compatibility

7.1.1 refreshes the third-party components bundled with the application and
built-in preview plugins while keeping the 7.1 preview behaviour.

- **Modern preview engines:** WebView2, PDFium, Magick.NET, MediaKit, Svg.Skia
  and the supporting media/document libraries now use their latest compatible
  stable releases.
- **CSV preview remains compatible:** the CsvHelper 34 parser changes are
  handled explicitly, including delimiter detection, malformed-row recovery and
  the existing 10,000-row preview limit.
- **Shared plugin dependencies stay aligned:** WebView2 native loaders and the
  application-level managed DLLs are rebuilt together so previews do not mix
  old and new component versions.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  444 automated tests passed.

## QuickLook-Next 7.1.0

### Archive browser redesign and faster preview switching

7.1.0 turns the archive preview into a complete two-pane browser. The left side
shows the archive hierarchy and the right side renders the selected file with
the same plugin, theme and WCA backdrop as a normal preview.

- **Browse and preview without leaving the archive.** A single click previews
  the selected entry in the right pane. Double-clicking a file or pressing
  Enter opens it in a full preview window for immersive reading, zooming and
  document controls.
- **A resizable archive workspace.** The split between navigation and preview
  can be dragged and is remembered for the next archive. The navigation tree
  opens every folder by default, keeps complete archive paths in tooltips and
  virtualizes large trees.
- **Search stays available at the bottom of the sidebar.** Match counts no
  longer push the search box around, matched text is highlighted, and previous,
  next and clear controls sit inside the search field. Ctrl+F, Enter, F3 and
  Shift+F3 remain available.
- **Archive information is clearer.** File and folder counts plus compressed
  and uncompressed sizes use one consistent `Label: Value` format and stay in
  the right pane's compact footer.
- **Switching files is faster and visually stable.** Selection debounce was
  reduced from 120 ms to 50 ms, recently extracted entries are kept in a
  bounded 12-item/64 MB temporary cache, and the previous preview remains
  visible until the replacement is ready. Cached files are removed when the
  archive preview closes.
- **Full archive-entry previews behave like normal previews.** Reload,
  fullscreen and keyboard commands are routed to the detached preview while
  the archive browser stays open.
- **Manual update checks now always show their channel controls.** Even when no
  newer release exists, a manual check can display the up-to-date dialog and
  let stable users opt into Beta previews; automatic no-update checks remain
  silent.
- **Validation:** Release build completed with 0 warnings and 0 errors; all
  444 automated tests passed.

## QuickLook-Next 7.0.0

### Stable .NET 11 release

7.0.0 promotes the tested 7.0.0-beta.1 build to the stable update channel.
Preview rendering, application layout, settings behaviour and archive-preview
fixes are unchanged from the beta. The Beta-channel accessibility issue found
during release testing is intentionally deferred to the next release so this
stable build stays identical to the version that passed local testing.

- **Stable channel:** the 7.0.0 installer is published as a normal release and
  becomes the default update for 6.x users.
- **Same tested runtime:** all 30 projects continue to target .NET 11, and Setup
  still verifies the x64 Windows Desktop Runtime before replacing files.
- **Same tested previews:** archive search and navigation, same-name archive
  routing, Office page switching, Markdown fallback, PDF/image/video lifetime
  handling and the other beta.1 improvements are included without additional
  behavioural changes.
- **Validation:** Release build completed with 0 warnings and 0 errors; the
  437-test suite passed before the stable promotion.

## QuickLook-Next 7.0.0-beta.1

### .NET 11 runtime migration

7.0.0-beta.1 moves the complete application and plugin set to .NET 11. The
proven 6.8.0 preview rendering, application layout and settings behaviour stay
in place, with targeted archive-preview compatibility fixes for this beta.

- **All 30 projects now target .NET 11.** The app, shared host, tests and every
  built-in plugin use `net11.0-windows`; runtime configuration requests .NET 11
  Windows Desktop rather than mixing runtime versions.
- **The installer checks the prerequisite before replacing files.** Setup reads
  the registered x64 Windows Desktop Runtime list and aborts cleanly if the
  .NET 11 runtime is absent, which also prevents an automatic update from
  leaving a non-starting installation behind.
- **Builds are reproducible.** `global.json` pins the .NET 11.0.100 feature band,
  and both GitHub Actions workflows use the .NET 11 SDK.
- **Existing configuration and plugins remain compatible.** The plugin contract,
  settings format, user-data paths and WCA material path are unchanged.
- **Same-name folders no longer steal archive previews.** When Explorer shows a
  folder and a ZIP as the same visible name, the item actually under the pointer
  now wins instead of the accessibility row index, which can be ordered
  differently from the shell view. Details-row matching now requires a whitespace
  separator, so a folder name no longer absorbs a later `.zip` extension. If
  the shell view cannot report both positions, Explorer's matching accessibility
  item keeps the middle-button preview from falling through to a new tab.
- **Malformed archive paths no longer abort the complete listing.** Dot
  segments and mixed separators are normalized, duplicate paths keep the first
  entry, and blank or invalid entries are skipped.
- **Unusual entry names can be previewed safely.** Temporary copies use a
  bounded, Windows-safe filename that preserves the extension, including for
  long names, trailing dots/spaces and reserved device names.
- **Archive failures are explained accurately.** Encrypted entries, incomplete
  or missing-volume archives, damaged/unsupported formats and disappeared
  entries now have separate localized messages in English, Simplified Chinese
  and Traditional Chinese.
- **Very large archive listings keep the UI responsive.** Progress notifications
  are throttled to at most roughly eight per second instead of one per archive
  entry and are marshalled to the UI thread, while closing or switching the
  preview cancels the background scan promptly.
- **Large archive trees scroll without creating every row.** The folder tree now
  virtualizes off-screen entries with reusable containers, and its single root
  is expanded once after layout instead of running work on every layout pass.
  Sorting, indentation, selection and nested-file preview behaviour are unchanged.
- **Archive keyboard navigation is predictable.** Tree rows retain native
  Up/Down and Left/Right navigation, while Home and End move focus to the first
  or last tree item. Moving through a long directory keeps the active row in view.
- **Large archives can be searched in place.** A search field filters file names
  and complete internal paths, keeps the matching folder hierarchy visible and
  opens those folders automatically. Multiple terms must all match, searching
  runs in the background after a short pause, and Escape clears the filter and
  restores the complete tree.
- **Archive search is reachable and reversible.** The search field now sits below
  the file tree so the auto-hiding top bar cannot cover it, while the archive
  name stays visible above the list. The tree and search controls use white
  text for acrylic contrast, including every file-row label. Ctrl+F focuses the
  field, Enter opens the first matching file, and clearing search restores the
  previous expanded folders, selection and scroll position.
- **Search results are easy to scan and move through.** The search field shows
  the number of matching files, matched text is highlighted in gold, F3 advances
  to the next result and Shift+F3 returns to the previous one. The current
  position is shown as `3 / 12`, every row exposes its complete archive path in
  a tooltip, and rapid key presses advance without repeating the same result.
  Compact previous, next and clear buttons make the same navigation available
  with the mouse and disable themselves when they have no useful action.
- **Archive PE previews no longer race temporary-file cleanup.** Metadata reads
  now handle a preview being closed while the background task is still running,
  so a missing extracted file is ignored instead of surfacing as an unobserved
  task exception.
- **The exception-report window now has a safe fallback.** If its own layout
  fails, the damaged window is closed and a native message box shows the error
  and log location instead of repeatedly triggering the same failure.
- **XMind layouts tolerate incomplete column positions.** A missing column for
  an individual topic no longer aborts layout with `KeyNotFoundException`.
- **Lazy plugin route coverage is regression-tested.** The snapshot normalizes
  extension keys and verifies every route points to a known built-in plugin.
- **Office previews always show the latest selection.** Rapid worksheet and
  page switches can overlap their background renderers, so only the newest
  result may replace the page. Superseded results release their picture folder,
  and a canceled render no longer becomes a UI-thread exception.
- **Markdown failures recover immediately.** A missing, locked or malformed
  document now shows a transparent error page that participates in the normal
  first-frame handoff instead of waiting for the three-second fallback. The
  original exception and file path are written to the diagnostic log, and a
  later valid Markdown preview can reuse the same panel normally.
- **PDF loads stay safe after the preview closes.** A document parsed in the
  background is now released when its window has already moved to another file,
  and load errors are observed and logged even if the preview is gone. A
  dispatcher that has already shut down can no longer leave an unhandled task
  or an undisposed PDF behind.
- **Image zoom notifications belong to the current preview.** The delayed
  zoom-settled callback now uses the panel's own UI timer, so closing or
  switching an image cancels the pending notification instead of scheduling
  work against a retired panel.
- **Video teardown is serialized on the UI thread.** Media and player event
  handlers are detached before closing, while only the native player disposal
  runs in the background. This removes the old worker-thread mutation of the
  visual-tree field and makes rapid switching safer.
- **Validation:** all 30 projects build in Release with 0 errors, and the
  437-test harness passes on .NET 11.

## QuickLook-Next 6.8.0

### Optional Beta preview update channel

6.8.0 adds an opt-in preview channel while keeping stable updates as the
default for every existing installation.

- **Stable remains the default.** The update prompt shows a new “Receive Beta
  preview updates” checkbox that is off unless the user enables it.
- **The choice is remembered.** Manual and automatic update checks follow the
  saved channel after the application restarts.
- **Beta releases can be checked immediately.** Changing the checkbox saves the
  preference and starts a fresh update check without ignoring the release that
  was already shown.
- **Release ordering understands prereleases.** Tags such as
  `6.8.0-beta.2` and `6.8.0-beta.10` are ordered correctly, drafts are ignored,
  a stable release wins over a prerelease with the same core version, and an
  installed beta can advance to a later beta from the same release line.
- **No extra tray-menu entry.** The channel switch stays inside the update
  window, so the tray menu remains unchanged.
- **Release quality.** 393 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.9

### Markdown material, tables and formula rendering

6.7.9 finishes the Markdown preview pass by making its layout materials match
the application window and by fixing inline LaTeX formulas.

- **The Markdown table of contents is genuinely transparent.** It now exposes
  the window's WCA material instead of painting a second opaque panel.
- **Tables use the same material language.** Row backgrounds are alpha tints
  rather than solid black or white blocks.
- **Wide tables scroll independently.** Their columns keep their natural width
  without stretching or clipping the reading column.
- **Inline LaTeX delimiters survive Markdown parsing.** Formulas such as
  `\(3\times10^8\)` now render as multiplication and superscripts instead of
  leaking their source text.
- **Mermaid uses its current asynchronous renderer.** Diagram source is safely
  preserved, dark/light changes re-render the diagrams, and a failed diagram
  shows readable source instead of an empty block.
- **Release quality.** 383 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.8

### Built-in User Guide with remembered reading state

6.7.8 adds a complete in-app guide and makes it behave like a long-lived
reference surface instead of a one-session help window.

- **The guide is available from the tray menu.** The new User Guide entry sits
  directly below Clean cache and opens without leaving the app.
- **The guide can be searched.** A left-hand section index and search field jump
  between quick start, controls, supported previews, settings, performance,
  plugins, updates, shortcuts, troubleshooting and feedback.
- **English and Simplified Chinese are included.** The guide follows the
  selected UI language and can also be switched manually from its header.
- **The guide remembers where you were.** The last section, window width and
  window height are restored the next time it opens.
- **WCA Acrylic matches the tray menu.** The guide now uses the same 30% WCA
  recipe, without the native resize frame that previously covered the material
  and made the window look like two surfaces.
- **Borderless resizing remains available.** Transparent edge and corner hit
  targets resize the window while preserving the WCA surface.
- **No network or WebView2 overhead.** Guide copy is embedded in the app and
  opening it starts no background request.
- **Release quality.** 383 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.7

### Low-memory release no longer waits on an invisible WebView2 host

6.7.7 fixes low-memory mode reaching its idle deadline while continuing to hold
the warm preview footprint indefinitely.

- **The invisible host is no longer treated as a user window.** A warm WebView2
  control is intentionally kept inside an off-screen WPF host with a valid
  window handle. Windows reports that host as visible, but it has no user-facing
  UI and no longer blocks the low-memory restart.
- **Real windows still protect the restart.** Settings, plugin management,
  update dialogs, tray menus and every other ordinary visible window continue
  to delay the restart until they close.
- **The release is observable in diagnostics.** A successful idle release now
  reaches `restarting to release the preview footprint` instead of repeatedly
  reporting an untitled window as the blocker.
- **Release quality.** 383 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.6

### Readable scrolling previews for ultra-long images

6.7.6 fixes very tall and very wide images being reduced to an unreadably small
size in order to fit both axes inside the preview window.

- **Long images fit their short edge.** Images with a long-to-short ratio of at
  least 3:1 now preserve a readable width or height and make the long edge
  scrollable. Ordinary images keep the existing contain-to-fit behaviour.
- **The preview opens at a useful size.** A vertical long image keeps its
  natural short-side width and uses up to 80% of the work-area height; a
  horizontal long image does the opposite.
- **The first frame keeps the original aspect ratio.** Initial decoding no
  longer compresses the long edge into the smaller preview window, avoiding a
  soft first frame followed by a sharper reload.
- **Scrolling follows the image direction.** The wheel scrolls vertically for
  tall images and horizontally for wide images; Ctrl+wheel continues to zoom.
- **Long images open at their beginning.** Fit-to-window returns tall images to
  the top and wide images to the left instead of anchoring their centre.
- **Other previews are unchanged.** PDF pages and ordinary image previews keep
  their previous fit calculations.
- **Release quality.** 381 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.5

### Configurable preview warm-up and event-driven low-memory windows

6.7.5 lets each user choose how much preview work to keep ready while making
low-memory release decisions from fixed activity windows instead of per-preview
timestamps.

- **Preview warm-up is configurable.** The tray menu can prepare the 1, 3, 5 or
  8 most-used warmable preview families. Three remains the balanced default,
  and the choice is persisted and applied after restart.
- **Unsupported families no longer consume warm-up slots.** Usage ranking is
  filtered before taking the requested count, so video, Office, PE and other
  families that cannot be prepared safely do not displace PDF, archives or
  other useful preview types.
- **Low-memory decisions use fixed windows.** Any preview during a window keeps
  the process warm for one more complete window; a complete window without a
  preview releases the warmed footprint. Repeated previews do not move the
  deadline or record another timestamp.
- **Open previews remain protected.** A preview still open at a window boundary
  counts as activity and is never closed by low-memory release.
- **The tray menu is shorter.** The redundant standalone Open Data Folder entry
  has been removed; the Data & Cache window still provides the same action.
- **Release quality.** 374 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.4

### Reliable low-memory release when another window is open

6.7.4 fixes a case where low-memory mode reached its idle deadline but could
not release memory for the rest of the process lifetime.

- **A blocked release is retried automatically.** When a dialog, panel or other
  app window prevents a restart, the warm session remains active and checks
  again every five seconds instead of being ended permanently.
- **Closing the blocking window completes the release.** The process now
  restarts as soon as the other window is no longer visible, returning the
  native preview footprint that an in-process cleanup cannot release.
- **The blocker is visible in diagnostics.** The log records the window class,
  title and state that delayed the restart.
- **Normal previews remain protected.** An open preview still prevents the
  restart, and opening a new preview or disabling low-memory mode cancels the
  pending release.
- **Release quality.** 371 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.3

### A consistent acrylic update-history window

6.7.3 makes Update History use the same WCA acrylic surface as the tray menu
and removes the separate window treatment that caused black edges and a
double-window appearance.

- **The tray menu material is reused directly.** Update History now uses the
  same tint, border, corner treatment and WCA acrylic implementation as the
  tray menu, including the same result after the window loses focus.
- **The extra window frame is gone.** The native resizable frame that covered
  the acrylic surface has been removed. The outer window now keeps a stable
  size while the divider inside the content can still be dragged.
- **Window actions follow the usual order.** Update History now places
  `Refresh` before `Close`, with `Close` at the far right.
- **Tray actions are shorter and cleaner.** Custom menu labels no longer keep
  dialog ellipses or access-key characters, and `Data cache...` is now shown as
  `Clean cache`.
- **Release quality.** 370 unit tests pass with a Release build of 0 warnings
  and 0 errors.

## QuickLook-Next 6.7.2

### Browsable release history and more compatible release notes

- **Update history is now available from the tray menu.** Users can browse
  recent stable releases, select any version, and read its notes after
  updating without opening GitHub.
- **The history is loaded only on demand.** Nothing is written to a local
  changelog cache, and the list is capped at 20 stable releases with bounded
  note sizes. Closing the window releases the parsed release data.
- **Release notes handle more GitHub formats.** Task and nested lists, tables,
  GitHub alerts, reference and relative links, images, strikethrough, HTML
  wrappers, line breaks, details blocks and fenced code are converted into
  readable desktop content.
- **Release metadata is more tolerant.** Conventional `v`-prefixed tags are
  displayed cleanly, `created_at` is used when `published_at` is absent, and
  non-HTTP release links are rejected.
- **Release quality.** 367 unit tests pass. The Release build has 0 warnings and
  0 errors.

## QuickLook-Next 6.7.1

### Better document navigation and clearer in-app updates

- **Office navigation stays out of the way.** Word documents now show their
  table of contents in a collapsible overlay, and its divider can be dragged to
  resize the navigation area without narrowing the document itself.
- **Word reading follows the current section.** The navigation highlights the
  active heading as the document scrolls, including headings that have no
  bookmark in the original file.
- **Archive layouts are adjustable.** The divider between the archive file tree
  and its preview can be dragged, and the selected split ratio is remembered.
- **Images work in archived Word documents.** DOCX media referenced by an
  extracted document now resolves correctly while previewing it from a ZIP or
  another supported archive.
- **The update dialog explains each release.** It now shows version and release
  date, renders Markdown notes, and links to GitHub without requiring users to
  leave the app just to read the changelog.
- **Release quality.** 359 unit tests pass. The Release build has 0 warnings and
  0 errors.

## QuickLook-Next 6.7.0

### Preview files inside archives

The archive viewer now has a directory tree on the left and a content preview on
the right.

- **Browse without leaving the preview.** Select a file in ZIP, RAR, 7-Zip, TAR,
  compressed TAR and the other supported archive formats to view its contents.
- **Reuse the normal viewers.** Images, text, Markdown, PDF, Office documents
  and other supported files use QuickLook-Next's existing preview experience.
- **Extract only what is selected.** The chosen entry is copied to a private
  temporary folder instead of unpacking the whole archive. Temporary copies are
  removed after switching files or closing the preview, with retry for native
  viewers that release file handles late.
- **Safe limits.** Entries larger than 512 MB and encrypted entries show a clear
  message instead of filling the disk or failing silently.
- **Release quality.** 347 unit tests pass. The Release build has 0 warnings and
  0 errors.

## QuickLook-Next 6.6.0

### Native XMind preview and visible automatic-update controls

6.6.0 adds a real mind-map preview for XMind files instead of relying on the
system thumbnail, and exposes the existing background update check as a setting.

- **Native XMind preview.** The viewer reads the topic hierarchy directly and
  draws the root topic, nested branches and connecting lines instead of showing
  a low-resolution Windows thumbnail.
- **Both file generations supported.** It reads newer `content.json` first and
  falls back to legacy `content.xml`, covering common XMind 2020+ and XMind 8
  documents.
- **Multiple sheets and view controls.** Multi-sheet documents can switch
  canvases, and the preview supports zoom buttons, `Ctrl + wheel` zoom, drag
  panning and fit-to-window.
- **Controllable automatic update checks.** The tray Options menu now includes
  an automatically check for updates toggle, enabled by default. Re-enabling it
  performs an immediate quiet check; the existing manual check remains available.
- **Release quality.** 343 unit tests pass, including parsing and UI-layout
  coverage with a real XMind sample. The Release build has 0 warnings and
  0 errors.

## QuickLook-Next 6.5.1

### Low-memory release is reliable after idle

6.5.1 fixes an idle-release regression that could leave the process at its
post-preview memory footprint after the configured wait.

- **The deadline no longer depends on the UI queue.** The low-memory countdown
  now uses an independent background timer and marshals only the final release
  decision to the UI thread. The previous low-priority WPF timer could remain
  queued indefinitely in a tray-only process.
- **An open preview is still protected.** The app will never restart while a
  preview is being viewed. Closing it starts a fresh wait.
- **Failed releases recover.** If the replacement process cannot be started, the
  session remains active and the timer is armed again instead of leaving the app
  permanently above its idle footprint.
- **The release path is diagnosable.** The log now records a reached deadline, an
  open-preview deferral, a new warm session after cold idle, and restart failures.
- **Release quality.** 337 unit tests pass with a Release build of 0 warnings and
  0 errors.

## QuickLook-Next 6.5.0

### A directly installable Setup.exe

6.5.0 adds a graphical installer for users who should not have to extract a ZIP and
find the executable among its supporting files.

- **One installer file.** Run `QuickLook-Next-Setup.exe` and follow the setup wizard.
- **Selectable installation directory.** The default is a per-user program folder,
  and the wizard accepts another location.
- **Shortcuts and uninstall.** The installer creates Start Menu and optional desktop
  shortcuts and registers a standard uninstall entry.
- **Automatic-update compatible.** An in-app update preserves the uninstaller
  bookkeeping, so an installed copy remains uninstallable after updating.
- **Installer and portable releases.** Releases now ship both
  `QuickLook-Next-Setup-<version>.exe` and `QuickLook-Next-<version>.zip`. The wizard
  always shows the destination page, and in-app updates download and run Setup silently
  while keeping the installation directory the user selected.

### Warm at launch, released after five minutes by default

6.5.0 separates startup preparation from idle-memory release, so the first preview
after installation gets the head start without keeping the warm footprint forever.

- **Startup is warm.** A normal launch prepares the preview window immediately and
  prepares the three most-used preview families from the local usage history. It no
  longer waits for the first preview.
- **Five minutes by default.** Five minutes after the last launch or preview activity,
  the app restarts silently and returns the preview footprint. The menu also gains a
  30-minute choice while retaining 90 seconds, 15 minutes, 1 hour, off and never.
- **No restart loop.** The replacement process starts in an internal cold-idle state
  with no warm-up or timer. The next real preview returns to a warm session and starts
  the wait again.

## QuickLook-Next 6.3.4

### Application and folder previews share one clear acrylic information card

6.3.4 unifies the information-card previews around the acrylic layout selected during
testing, while keeping the same proportions when moving between applications and
folders.

- **Application previews use the acrylic layout.** A fixed left panel centres a
  rounded icon card, a fading divider separates it from the details, and all text
  follows the active light or dark theme.
- **Folder previews match the same design.** Folder and application previews now
  use the same window size, icon proportions, divider and typography, so switching
  between them no longer changes the visual style.
- **Metadata is easier to read.** Folder metadata is split into modified date, size
  and item count. Every information line now uses the same `Label: value` format,
  font size and weight; dates use a compact short date and time, and long item counts
  can wrap without truncation.
- **Release quality.** 330 unit tests pass with a Release build of 0 warnings and
  0 errors.

## QuickLook-Next 6.3.3

### Application preview layout is centred and proportioned correctly

6.3.3 fixes the geometry of the application preview's icon area and the alignment of
the complete information block.

- **The icon pane is square.** The left pane is now 192 x 192 instead of a
  176 x 192 rectangle, so the icon has equal clearance above and below and on both
  sides at every display scale.
- **The content is centred.** The icon and details are treated as one block and are
  centred in the preview window instead of being anchored to the left edge.
- **No extra decoration.** The correction changes layout only; it does not add a
  visible border, card, or background behind the icon.

## QuickLook-Next 6.3.2

### Low memory mode now releases after a preview closes

6.3.2 fixes a case where low memory mode could remain at the post-preview footprint
after the preview had closed. The idle timer could fire and stop while the preview
was still open, and closing it did not schedule a fresh release.

- **Closing restarts the wait.** Opening, closing and ending a preview now notify the
  host through one shared path. After the preview closes, the release timer starts
  again from that moment instead of leaving the old timer stopped.
- **The preview footprint is released reliably.** Even when the previous timer already
  fired during an open preview, the process still restarts after the configured idle
  period and returns to the low-memory baseline.
- **Release quality.** 330 unit tests pass with a Release build of 0 warnings and
  0 errors. New coverage reproduces an old timer firing while the preview is open,
  then verifies that closing still starts a fresh idle wait.

## QuickLook-Next 6.3.1

### PowerPoint drawings are restored, with a native safety net

6.3.1 is a focused PowerPoint release. It keeps the self-rendered preview and its
cleaner interface, but expands the amount of the presentation drawing model that
can be reproduced without Microsoft Office.

- **Decks scroll continuously and the rail follows.** All slides form one vertical
  deck, mouse-wheel movement carries through page boundaries, and the slide list
  updates as the visible page changes.
- **More slide content is drawn.** Shape groups, picture fills and crops, rotations,
  transparency, duotone effects, gradients, preset and custom vector geometry,
  straight/bent/curved connectors, arrowheads, charts, tables, and precomputed
  SmartArt shapes and text are now rendered in the custom view.
- **PowerPoint preview has a fallback.** PPTX and PPTM files use the custom renderer
  first. If its page cannot be created or WebView2 cannot start, QuickLook Next
  switches to the registered native PowerPoint preview handler instead of showing
  a broken page.
- **Release quality.** 329 unit tests pass with a Release build of 0 warnings and
  0 errors. The new coverage exercises inherited layout data, picture relationships,
  vector drawing, connectors, charts, tables, SmartArt text geometry, and viewer
  routing.

## QuickLook-Next 6.3.0

### PowerPoint content is back, and first-time plugin installation works

6.3.0 fixes two regressions that could make supported files appear broken: PowerPoint slides
that rely on inherited placeholder definitions, and the first plugin installed into a fresh
portable profile.

- **PowerPoint placeholders inherit their real layout.** Titles and body text now take position,
  size, font size, colour and alignment from the slide layout and master when the slide does
  not repeat those values. This restores the text that was previously dropped, including
  layouts that inherit their geometry from the master.
- **PowerPoint relationships resolve correctly.** Slide, layout, master and picture targets are
  resolved relative to their owning package part, so title-page content and slide images are
  included. Picture caching now uses the resolved package path, preventing two slides that both
  use `rId1` from showing each other's image.
- **The first plugin installation succeeds.** The installer now creates the missing
  `UserData\QuickLook.Plugin` folder before moving the verified package into place. Previously
  the download and hash could pass, then installation failed with `DirectoryNotFoundException`.
- **Release quality.** 328 unit tests pass with a Release build of 0 warnings and 0 errors. New
  coverage exercises inherited PowerPoint geometry and styles, relative picture relationships,
  cross-slide image isolation, and installation into a fresh portable profile.

## QuickLook-Next 6.2.1

### A stable Data & cache backdrop and a clearer action row

6.2.1 fixes the Data & cache panel losing its acrylic backdrop after the window sized itself
to its content, and tidies the action area.

- **The backdrop survives layout.** The acrylic material is applied again after the final
  content size is known, and refreshed on load and size changes, instead of falling back to
  an opaque black surface.
- **The duplicate folder entry is gone.** The tray menu already has Open data folder, so the
  panel no longer repeats it.
- **The actions have one clear row.** The order is Clear cache, Clear diagnostic log, Close.
  Clear diagnostic log uses the same button style as Clear cache, and its name now says
  exactly what it removes.
- **Release quality.** 326 unit tests pass with a Release build of 0 warnings and 0 errors.

## QuickLook-Next 6.2.0

### Sharper PDFs, steadier previews, and a faster repeat path

6.2.0 focuses on PDF clarity and page-switching smoothness, while making image, Office,
video, and web-based previews more stable when reopened or switched back and forth.

- **PDF redraws on demand.** Bounded caches hold documents, page bitmaps, and thumbnails so
  reopening a file no longer reparses and rerenders it. Adjacent pages are prepared ahead of
  time, and rapid page changes keep only the newest request. Zooming keeps the page size
  stable; a 40 MP per-page render limit falls back to a sharp visible-area overlay, with the
  two most recent tiles reused when panning back and forth.
- **Large documents navigate more lightly.** Long PDFs use a compact page-index list, and
  thumbnail scrolling prioritizes the visible page range.
- **Office previews reopen faster.** Parsed documents are cached by path and modification
  time, reducing reload work when a preview is closed and reopened or cycled with the mouse
  side buttons.
- **Preview handoff is more reliable.** WebView2 environments are shared across plugins, page
  lifetimes are tighter, and an old page can no longer replace a newer preview. Preview
  cycling also finds the right sibling when files share a name but not an extension.
- **Image sizing and zoom are corrected.** Fit-to-window, image size, and zoom state stay
  consistent; images no longer animate into place, and repeated size changes no longer make
  the view jump.
- **Video reveals more smoothly.** The poster frame remains visible until the first real video
  frame appears, reducing the black flash at the start.
- **Release quality.** 326 unit tests pass with a Release build of 0 warnings and 0 errors.
  New tests cover PDF caching and scheduling, Office caching, preview lifetime, video reveal
  timing, and instance identity.

## QuickLook-Next 6.1.1

### A faster start, a lighter first image, and a clearer cache panel

6.1.1 moves the most expensive cold-start and image-preview work off the critical path, and
finishes the cache panel with categories and safe cleanup boundaries.

- **The tray appears sooner.** The preview window moved from the startup critical path to the
  first Background turn, taking the measured startup path from 231-245 ms to 88-93 ms. The
  window is still prepared in the background at about 230-240 ms, and a preview requested
  earlier creates it on demand.
- **Closing a preview no longer rebuilds it synchronously.** The next window is built on the
  following Background turn, removing about 120 ms of UI blocking after Esc. Pressing Space
  during that gap creates the window on demand.
- **Warm-up yields to real previews.** Usage-history reads and sample cleanup run off the UI
  thread, and warm-up stays out of the UI thread for 1.2 seconds after a real preview request,
  so rapid previewing wins.
- **Image dimensions are read from the header.** WIC reads the size first; Magick.NET is only
  the fallback for formats WIC cannot open. Preparing a 1.6 KB PNG dropped from about 653 ms
  to about 10 ms, and a 6000x4000 image shows in about 152 ms once the window is warm. The
  measured size stays consistent with the pixel decode.
- **The data/cache panel reports categories.** WebView2 cache, preview temp files, update
  leftovers, and settings/logs are measured separately. Cleanup removes rebuildable caches
  and preview temp items older than one day while keeping recent files, in-use files, and the
  cache roots.
- **Shared plugin dependencies have one copy.** Identical managed dependencies are published
  once in the application root, packaging rejects duplicates, and FontViewer keeps exactly one
  `freetype.dll`.
- **Release quality.** 217 unit tests pass, the Release build has 0 warnings, and new timing
  scripts cover startup, preview phases, and plugin loading.

The remaining cost of the very first image preview is still the window's first real-size
presentation on screen; that is the next optimization target.

## QuickLook-Next 6.1.0

### A steadier preview pipeline, with a smaller runtime

6.1.0 hardens the handoff between previews and removes work that used to keep stale files,
pages and metadata alive after a switch.

- **Web previews finish only when they still own the window.** Markdown, HTML, Office, CHM,
  Mail and font previews now cancel or ignore a navigation that belongs to a superseded
  document. Closing or switching a preview quiesces the old WebView2 page, and late resource
  or ready events can no longer replace the new content.
- **Office temporary files are bounded.** A preview drops its image/page folder when it goes
  away, and folders left behind by a crash are removed at the next Office plugin start.
- **Slow reads no longer freeze the preview.** CSV parsing and MediaInfo text scans run off
  the UI thread with cancellation, so a quick switch does not wait for the previous file.
  RTF files above 2 MB show a clear notice instead of blocking the window.
- **Unknown media is identified from its header.** Files without a known media extension are
  checked by signature before MediaInfo is opened, including the TypeScript-versus-MPEG-TS
  distinction; confirmed non-media results are cached.
- **Video metadata has a real cache policy.** Entries are validated against the file version,
  evicted by least-recent use under a bounded byte budget, and completed background probes no
  longer remain in the table.
- **Smaller release directory.** Shared WebView2 and MediaInfo assemblies now live once in the
  application root instead of being copied into every plugin folder. The build check rejects
  those duplicates, as well as the removed WinRT projection, before packaging.
- **Release quality.** 214 unit tests pass, the Release build has 0 warnings, and a repeatable
  `QKN-Test` generator creates a broad local preview test set.

## QuickLook-Next 6.0.0

### A preview switch that hands over instead of flashing through

6.0.0 is the first release where a preview switch is one owned pipeline: the previous content
stays on screen while the next one is prepared, and work that belongs to a superseded request is
rejected instead of arriving late.

- **One preview, one context.** Every preview gets its own `ContextObject`; theme and window
  settings survive the change, but a plugin still holding the old context cannot write into the
  new one. The same rule covers queued `View` calls, shell selection reads and WebView2
  navigation: only the newest request may render.
- **First-frame handoff for web content.** Markdown, RST, AsciiDoc, Jupyter, HTML, EML/MSG, CHM,
  SVG, PlantUML, Graphviz, draw.io, Excalidraw, Lottie, SVGA and TGS are prepared off the visible
  surface and replace the old page only after their first content frame exists. A page that never
  reports readiness falls back to the swap after three seconds.
- **Rapid input stays ordered.** Side-button steps are serialized and a burst is folded into one
  net move; a late shell selection cannot replace a newer one; the switch cadence gives a burst a
  short settle window without delaying the first switch after a pause.
- **Images open at the size they are displayed.** The first frame is decoded in device pixels, so
  the fit view no longer magnifies a DIP-sized bitmap - the visible "zoom-in" and the mismatch
  with the window are gone. Zoom accounting keeps the visible size across re-decodes, and one
  large decode at a time stops arrow-key browsing from piling up 20-60 MP decodes.
- **The old preview is quiesced, not torn down.** Video pauses, image detail requests stop, and
  web pages freeze their animations while the old frame remains the visual bridge.
- **Smaller surface.** OCR and Share were removed; the preview-family warm-up is fixed to the
  three most-used families, chosen from local usage history, with no extra switch.
- **Hardening.** Plugin installs verify size, SHA-256 and the install target; the updater accepts
  only GitHub hosts and full digests; settings and state files are written atomically; open-with
  arguments are quoted correctly; background startup work is cancelled on exit.
- **Release quality.** 180 unit tests, 0 warnings in the Release build, and CI now also runs the
  runtime footprint check. The appx manifest and the assembly version are 6.0.0.

## QuickLook-Next 5.8.0

### Every preview family is prepared, and it starts when you do

The warm-up prepared the two most-used preview families, and the low memory mode skipped it outright.
Both halves of that cost more than they saved.

- **The whole family list is prepared by default now.** The old default of two was chosen on the
  assumption that the WebView2 families are expensive to leave behind. Measured on the 5.7.1 build
  (single 200 % display, tray process, nothing previewed, 75 s after start): 147 MB private /
  228 MB working set with the warm-up off, 179 / 267 MB with the two families of the old default, and
  217 / 320 MB with all eight. Every family therefore costs 70 MB private, and the six the old default
  left out cost 32 MB between them - a third of what the window warm-up already pays in the normal
  mode, for the formats a user is most likely to open next. The usage history still decides the
  *order*, so the family this user opens most is ready first. `<WarmUpFamilyCount>` (0-8) and
  `<WarmUpPreviewFamilies>` still cap or switch the whole thing off, and the 5.7.x behaviour is one
  setting away (`<WarmUpFamilyCount>2</WarmUpFamilyCount>`).
- **The low memory mode no longer skips the families for the whole session.** It is a per-session
  cost, so it must not be paid while the app is idle - but "not while idle" had been implemented as
  "never", which left the second format of a session as slow as the first one ever was. The warm-up
  follows the preview session now, the way the window warm-up has since 5.6.2: the first preview of a
  session starts it, and every preview after that one is prepared. Measured in that mode: 75 MB
  private with nothing previewed (unchanged), and every family prepared once the first preview is on
  screen.
- **The family that is on screen is skipped.** A plugin keeps its panel in its own fields - `View`
  assigns them, `Cleanup` disposes them - so preparing the family the user is looking at would take
  that panel out from under them. It is compared by name rather than by instance: the same plugin can
  be loaded more than once (the built-in folder and the data folder are both discovered) and the
  instance the warm-up resolves is not necessarily the one the window is showing - the first version
  of this check compared instances, and silently never fired.

Verified against the real app in both modes with `ql-smoke/verify-warmup-session.ps1`: normal mode
prepares all eight families while idle; the low memory mode prepares none until the first preview and
then all of them except the one on screen, with the open preview still rendering afterwards.

## QuickLook-Next 5.7.1

### A Word table is the width Word made it, and the preview shows a page instead of an empty surface

Two fixes to the Office previews from 5.7.0.

- **The Word page no longer grows a horizontal scrollbar along its foot.** Every table in the reported
  thesis declares `w:tblW w:w="5000" w:type="pct"` - Word's way of saying "the full width of the text
  column" - and the converter dropped it and emitted a bare `<table>`, so the browser laid each table out
  from its content instead of from Word's measure: the first one came out 719 px against a 660 px measure.
  A table wider than the sheet is what puts a scrollbar along the foot of the page area (measured: 8 CSS px
  of scrollbar, its thumb covering 92 % of the track - the same 660/719), and it also strayed past the
  paper's own margin. The declared width is honoured now: `pct` in fiftieths of a percent, `dxa` in twips,
  capped at 100 % because a table Word allowed to run into the margin (a 120 % table) would only bring the
  scrollbar back. `max-width:100%` on the table and `overflow-wrap:anywhere` in its cells are what make the
  cap hold: an auto-laid-out table is never narrower than the widest thing it cannot break, and `break-word`
  - the value the sheet itself carries - does not lower that floor.
- **The content area no longer goes black while a page is on its way.** This was not the cold start, and it
  was not the page failing to load: it is the browser's own empty surface. `NavigateToString` destroys the
  document that is on screen the instant it is called, so between that moment and the new page's first paint
  the browser has nothing to draw. Sampled frame by frame on a repeat preview of the reported document - a
  warm control, so no cold start left to pay - the content area was 100 % dark for 660 ms, RGB 23,23,23 and
  then 18,18,18, **with the rail already fully filled**: the document had been parsed and the panel was up,
  and the black was the canvas beside it. It therefore repeated on every preview, not only the first.
  Three things that do not work, each measured: a WPF layer above the browser cannot cover it (a WebView2 is
  an HWND of its own - the covered frames still read 18,18,18); the control's `DefaultBackgroundColor` does
  not reach that surface (set to pure red, the frames of that window contained no red pixel at all); and
  keeping the control hidden until its page arrived stops it loading (the sheet stayed blank). What does
  work is to lay an empty sheet in the page's own colour first, and then navigate to the document on the
  preview's own virtual host instead of handing it over as a string - a normal navigation keeps the frame it
  has until the new document can paint, which is why a browser does not flash between pages. The
  placeholder colour is the page's own now (white for Word and Excel, `#F3F3F3` for a PowerPoint desk)
  rather than the app theme's tint, which was `#171717` in dark mode.
- **A cold preview starts sooner.** The Chromium controller used to be asked for only once the document had
  been parsed - strictly serial, 195 ms of parsing and then 287 ms of controller, with an idle UI thread the
  whole time. Bringing the controller up while the document parses took the reported document from 1320 ms
  to 1054 ms. The page itself still takes what it takes to load (700-900 ms for that thesis); what changed
  is that the wait is the colour of paper rather than black. The empty sheet costs about what a blank page
  costs to load, which is the ~100 ms the extra navigation adds.
- **A workbook takes the same path**: its page carries no pictures and so arrives without a temp folder,
  which is made on demand so the spreadsheet preview gets the document navigation too.

Verified frame by frame against 2024论文-V2.docx and 控制变量表.xlsx (no dark frame at all, from the first
frame to the page) and by eye against ZUST-Template.pptx, on a 200 % screen.

## QuickLook-Next 5.7.0

### The Office previews are a rail and a page now

The self-rendered previews - Excel, Word and PowerPoint - have the PDF panel's shape: the file's own
structure in a rail down the left, the page beside it. None of it needs Office installed; the OOXML is
parsed in-house and drawn in WebView2.

- **Word draws the document as the sheet of paper it would print** - the section's own page size (`w:pgSz`)
  with the section's own margins as its padding - and the window is asked for that sheet beside the rail, so
  the page fills the window edge to edge instead of being a column the full width of it. The reported
  document used to run 855 DIP wide; it is 816 CSS px of paper now, scaled into the window it is given.
  Word's own page breaks are not drawn: `w:lastRenderedPageBreak` records where its last layout broke, and
  that layout is not the one this renderer produces (on that document the abstract came out across two sheets
  while the contents sat on one). Reading on is a scroll. A section that began on a new page by way of a run
  of empty paragraphs - the document carries no page break of its own: twelve runs of four or more stand
  through its body - is one blank line now instead of a screenful.
- **Word's rail is the document's outline**: its headings, and its table of contents where the document has
  one, indented by level, each row a jump to the paragraph it names. The contents itself is drawn as it
  reads - entry, dotted leader, page number - and its rows are matched to the paragraph each one points at,
  because the bookmarks Word writes go stale (the reported file links `_Toc228813823` while its body carries
  `_Toc224322068`, so every row was a link to nowhere).
- **PowerPoint** shows one slide at a time with the deck in the rail. Grouped shapes are composed through
  their group transform (a design template keeps nearly everything inside groups, which is why templates came
  out nearly empty), tables are drawn instead of skipped, charts get a labelled placeholder, an empty
  placeholder stays out, and the slide master with its layout is drawn as a layer under the slide.
- **Excel** lists the workbook's worksheets in the rail, each with the row count the workbook records - the
  preview used to show the first sheet and never mention the others - and the page says what is on screen
  ("rows 1-300 of 66,353"; a test workbook has 66,353 rows where the old preview silently stopped at 300).
  The footer walks or jumps through the file over WebView2's own message channel.
- **Pictures a page references** are written to a per-preview temp folder and served over a virtual host
  instead of being inlined as base64: a template's 25 MB photo became 34 MB of HTML for a single slide, and
  for Word the inlined pictures routinely pushed the page past `NavigateToString`'s 2 MB limit, which fails
  the whole navigation rather than one image. The folder goes away with the panel.

Verified against 2024论文-V2.docx, ZUST-Template.pptx and 控制变量表.xlsx on a 200 % screen. `.doc`, `.xls`,
`.ppt` and the rest still go through the system preview handler, as before.

## QuickLook-Next 5.6.18

### The plugin manager is the Plugin Market now

- The panel and its tray entry are called **Plugin Market**: `Manage Plugins...` became `Plugin Market...`
  in the tray menu, and the window title (`Manage Plugins`) became `Plugin Market`.
- It opens on its **Browse** view - the catalogue of third-party plugins - instead of the installed list, so
  the market is what you see first and the installed list is one click away. The catalogue therefore starts
  loading as the window opens (it is cached, so a warm start shows it immediately).
- Both strings existed in three language blocks (English, Chinese Simplified `插件市场`, Chinese Traditional
  `外掛市場`) and were updated there. The other ~27 blocks never carried these keys and keep falling back to
  the English text, exactly as they did when the entry still read `Manage Plugins`.
- The READMEs in both languages carry the new name and note the market-first default.

## QuickLook-Next 5.6.17

### The icon-and-details panels get their layout straight

- A long product version - reported on `v2rayN.exe`, whose version string runs to 50 characters - widened the
  content past the window and pushed the icon off the left edge. The details block is now clamped and the
  value cells trim, so the icon keeps its own pane whatever the file carries.
- The block had been left content-sized and centred inside a window up to twice its width: the icon all but
  touched the text (12 DIP) while the block floated in about 100 DIP of empty space either side. The window
  is now split into two panes that fill it - a square one on the left holding the icon in its middle (128 DIP
  of icon, 24 DIP of air either side) and the rest of the window for the details, which keep their own inset
  and are centred vertically. The window widths were re-tuned to match (executables 520 → 460 DIP; app
  packages 560/600/700 → 520/550/560/570/590).
- The icon also carried a `Margin="0,-20,0,0"` left over from the caption-strip era, which put it above the
  details' axis - 20 DIP from the top of the window and 45 from the bottom. It is centred now, and the last
  reminders of that strip (a 15 DIP spacer above the icon, the details' own top spacer) are gone.
- This covers the folder card's siblings: PEViewer, ELFViewer and all twelve AppViewer panels. Verified with
  an executable, an MSI, an apk and a probe assembly carrying a v2rayN-length product version, at 200 %
  scaling.

## QuickLook-Next 5.6.16

### The icon-and-details panels are centred horizontally as well

- 5.6.15 took away the caption strip that pushed these panels' content down; the block itself was still
  anchored to the left of a window that is wider than most files need, so a short name and two or three
  size/version rows left every pixel of empty space on the right (reported on an executable preview: the
  window is 520 DIP wide, the block is about 350).
- The block - icon plus details - is now centred in the window. The three columns that used to stretch (the
  details column, the name column and the values column) size to their content instead, and the file name
  is capped so a long one wraps inside the window instead of stretching the block past it. The same edit
  covers the folder card, PEViewer, ELFViewer and all twelve app-package panels.
- Measured on a 200 % screen: the PE panel's blank space either side of the block went from 128 / 259 px to
  180 / 164, the MSI panel sits at 186 / 172 and the apk panel at 164 / 164. A deliberately very long file
  name wraps onto a second line with an ellipsis, nothing is clipped.
- Panels whose content is a list rather than a few rows - databases, crash dumps, prefetch - were never
  left-biased; they keep filling the window. The apk permission list is now as wide as its content instead
  of stretching to the window edge, which matches the rest of the panel.

## QuickLook-Next 5.6.15

### The information panels reserve no caption strip any more

- Every panel-style preview - the folder card, PE, ELF, app packages, databases, crash dumps, prefetch
  files and the plugin installer - told the window not to let the caption bar overlap its content. The
  window therefore reserved a caption height (32 DIP) above the content, which is right while the top bar
  is up and pure blank space while it is hidden. It is hidden in normal use, so the content sat a caption
  height lower than the window's own centre; on the folder card, which is a centred card, the blank above
  the icon was visibly 32 DIP wider than the blank below it.
- Those panels now own the whole client area and the window is exactly as tall as the panel asked for, so
  the content lands where the panel's layout intends it to. The folder card also carries 32 DIP of padding
  top and bottom, so the bar has blank space to appear on instead of the icon.
- Measured on the folder card (200 % screen): the icon's block sat 37 px below the window's centre before
  and 5 px after; the PE panel's window went from 226 to 200 DIP tall with its content centred in it.
- Trade-off, unchanged from the image and video previews: the top bar, revealed while the pointer is in the
  top strip, now floats over the panel's own top margin instead of a dedicated band.

## QuickLook-Next 5.6.14

### A dot in the name of a desktop icon, and a preview that faded into its own background

- A middle click on a **desktop** icon whose name has a dot of its own (`1.234.webp`, as reported) did
  nothing. The desktop resolves the name Explorer reports through its own code path, and that path was still
  using the older comparison that strips "the extension" from both sides - the bug 5.6.12 fixed for folder
  windows: `1.234` was compared as `1` against `1.234`. `7.webp` has no dot besides its extension and kept
  working, which is what was reported. The desktop now uses the same matcher, so ellipsised, dotted and
  details-row names are all handled the same way there.
- A WebP preview showed the picture and then **turned into the window's own background**. The detail
  re-decode (5.6.6) asks for the file's embedded thumbnail first and assigned whatever came back; WebP has
  none, so that was null, and assigning it wiped the frame already on screen. A still picture never triggers
  another frame, so nothing restored it. A null thumbnail is now ignored and the rendered frame stays.
- Both were verified on the reported files, including zooming past the decoded detail.

## QuickLook-Next 5.6.13

### Animated WebP previews render again

- An animated WebP whose frames have few colours showed nothing but the window's own background. Each
  frame is re-encoded as PNG and decoded by GDI+ on the way to WPF, and GDI+ hands a low-colour PNG back
  as an **indexed** bitmap (`Format8bppIndexed`) - while the conversion to a `WriteableBitmap` only knew
  24-bit and 32-bit RGB. The frame threw `NotSupportedException`, the frame set came back null, and the
  preview stayed empty (`Unsupported PixelFormat: Format8bppIndexed` in
  `UserData\QuickLookNext.Exception.log`).
- Frames are now drawn into a 32-bit ARGB bitmap before conversion, whatever the PNG inside them was
  encoded as.
- Static WebP files were unaffected: they take the ImageMagick path, which was verified with a lossy file,
  a lossless one, one with alpha and a 1355 KB photo, including zooming past the decoded detail.
- Verified with generated animated WebP files (with and without alpha, frames of a few colours each):
  the exception is gone and the frames render. `ql-smoke/make-webp-variants.py` builds them and
  `ql-smoke/probe-webp-preview.ps1` previews one and reports the log.

## QuickLook-Next 5.6.12

### The middle button works on a long file name again

- A middle click on a file whose name carries dots of its own - anything named after a date or a version,
  `产品需求文档 v2.1 评审版 最终稿.png` - did nothing. The name the accessibility layer reports for an item
  is its display name, which drops a known extension; comparing the two sides by "stripping the
  extension" then cut the reported name at the *last* of its own dots (`产品需求文档 v2`), so the two could
  never be equal. Longer names are more likely to contain a dot, which is why it looked like a length
  limit.
- The comparison now strips the extension from the *item's* name only and compares that against what was
  reported, which is both what Explorer means and unaffected by dots in the name.
- A label that Explorer really has shortened is recognised as well: an ellipsis-trimmed name (or a name
  cut short with no marker at all) matches the item that starts with it, and only when exactly one item
  matches - several files can share the visible beginning of a long name, and previewing the wrong one
  would be worse than doing nothing.
- The details view's whole-row report was previously matched by the extension rule by accident (stripping
  it also stripped the rest of the row); it is now recognised as a row, which does not change which item
  is found but makes the log say what happened.
- Verified with a real Explorer window and a 38-character dotted name, plus 12 unit tests over the
  matching rules (`ql-smoke/verify-longname-middle-click.ps1`, `QuickLook.Tests/ItemNameMatchTests.cs`).

## QuickLook-Next 5.6.11

### The plugin panel speaks every language now - starting with Chinese

- The Browse view's strings were never added to the translation file: not to Chinese, not to any other
  language, and not even to the English block. The code therefore fell back to its inline English
  default, so a Chinese interface showed `Available Plugins`, `Installed` / `Browse`, `Install`,
  `Refresh Index` and an English hint line. All 17 keys are now in the file: Chinese and Traditional
  Chinese in full (可安装插件（43）、已安装 / 可安装、安装、刷新索引…), the other 27 languages for the 15
  short labels, and the two long sentences (the install confirmation and the browse hint) for the 14
  languages whose wording the project can check - the rest keep the English sentence rather than an
  unreviewed translation.
- Plugin **descriptions** stay in English on purpose: they are the text the plugin authors publish.
- 21 strings still carried the access-key markers of upstream's WinForms menu (`(&U)`, `(&R)` and
  friends). This menu is WPF, so they were rendered literally - 「检查更新... (U)」. They are gone.
- The low-memory feature was called 低内存模式 and 省内存模式 in the same language file. The interface
  says 省内存模式, so the remaining strings follow it.
- The browse footer hint was longer than the box it lives in and was cut off mid-sentence, in English as
  well; the Chinese and English versions are shorter now and fit.
- Verified by running the panel with the interface set to Chinese: the Browse view reads
  可安装插件（43）/ 已安装 / 可安装 / 安装 / 刷新索引 with a complete footer line, and the tray menu has
  no `(U)`-style leftovers.

## QuickLook-Next 5.6.10

### The middle button previews desktop icons too

- The desktop is a folder view like any other - its icons are items with names and paths - so a middle
  click on one now previews it, and pressing it again closes the preview. A shortcut is resolved to its
  target first, the way the quick preview key treats a selection, so a shortcut pointing at a file the
  extension filter refuses behaves exactly like pressing Space on it.
- **How the desktop is resolved.** The name of the icon under the pointer comes from the same
  accessibility hit test the folder windows use, and it is matched against the entries of the user's and
  the public desktop folders - exact first, then by the display name an icon shows, because Explorer
  hides known extensions ("VScode" has to find "VScode.lnk"). The two routes that look more obvious do
  not work here: asking ShellWindows for the desktop's shell browser answered only every other time
  (the worker is an STA that does not pump messages), and sending `LVM_*` to Explorer's list view crosses
  a process with pointers in the message, which hangs.
- The empty desktop and virtual items (This PC and the like, which have no file path) are handed back to
  Explorer, like every other place that is not a file.

## QuickLook-Next 5.6.9

### The mouse's middle button previews the file it points at

- Press the middle button on a file in a folder window and that file is previewed, and selected in the
  folder so the highlight follows. Press it again on the file being previewed and the preview closes;
  press it on the preview window itself and the preview closes as well. Together with the side buttons
  stepping through a folder, previews can now be opened, switched and closed without the keyboard.
- **How the file under the cursor is found.** UI Automation (falling back to MSAA) names the item under
  the pointer, and the shell view of the folder window under the pointer turns that name into the item,
  its index and its path - the same view the side buttons already step through. Only folder windows are
  taken over, so a browser's middle click (a link in a new tab) is untouched.
- **Only the file items are taken.** A middle click in the navigation pane, on a toolbar or on the
  empty space of the list is given straight back to Explorer as real input, so its own middle click
  still opens a folder in a new tab and the list still pans with it. Taking the whole window was the
  first cut, and it silently swallowed the navigation pane's middle click.
- **The mouse hook belongs to the process now.** Until 5.6.8 it was installed by the preview window,
  which only exists once something has been previewed - so it could never see the press that would open
  the first preview. It is installed next to the keyboard hook at startup (see
  `Helpers/PreviewMouseHook.cs`), which also means the side buttons work before the first preview of a
  session. It is the same trivial hook body as before: decide, hand the work to a pool thread.
- The handle of the preview window is only asked for while a preview is showing, so a machine that has
  not previewed anything does not pay for the window (or its rendering stack) just because this feature
  is on.
- `<MiddleClickPreviews>` (`True` by default) turns it off; then the middle button is Explorer's again.
- Fixed on the way: `IFolderView.Item` hands out a PIDL relative to the folder being shown, and asking
  that PIDL for a filesystem path answered against the wrong parent - it resolved "img2.jpg" as a file
  on the desktop. The item is now built against its folder with `SHCreateItemWithParent`.
- Fixed on the way: the middle button's message ids were wrong (`0x0201`/`0x0202` are the *left*
  button; the middle button is `0x0207`-`0x0209`), so a left click inside a folder window was swallowed
  and ran the middle-click path - clicking a folder, or the window's close button, did nothing.
- Verified with real middle-button input over a parked folder window: nothing open - the preview opens
  on the file under the cursor; a preview open - it switches; the same file again - it closes; the
  preview window - it closes; and the side buttons, including the "no preview, leave the folder window
  alone" case, were re-checked after the hook moved (`ql-smoke/verify-middle-click.ps1`,
  `probe-folder-press.ps1`, `probe-idle-side-buttons.ps1`).
- And with a real Explorer window: a middle click on a file previews it, while a middle click on a
  folder in the navigation pane opens it in a new tab (the window's title grows "and 1 more tab") and
  the press is logged as given back (`ql-smoke/verify-navpane-middle-click.ps1`). A left click on the
  preview window now does nothing to the preview (it used to close it), while a middle click on it
  still closes it (`ql-smoke/probe-left-click.ps1`).

## QuickLook-Next 5.6.8

### The folder window navigates again while nothing is being previewed

- 5.6.7 took the mouse's side buttons whenever the cursor was over a folder window, which is what
  stopped the folder window from navigating its own history while a preview was open - but the test
  for "a preview is open" was the window's visibility, and the preview window is never really
  invisible: after the first preview the app parks a warm window off-screen (`-32000,-32000`) and
  keeps it shown for the session. That parked window therefore took the buttons with nothing being
  previewed at all, and the folder window's back/forward did nothing.
- The buttons are now only the preview's while a file is actually being shown (`_path` is set while a
  preview is loaded and cleared when it is unloaded). With nothing being previewed the hook leaves the
  press alone and the folder window navigates as it always did.
- Verified with the parked warm window in place: no preview - the press goes to the folder window; a
  preview open - a press over the preview or over the folder window steps the preview, and a press
  over the desktop is still let through.

## QuickLook-Next 5.6.7

### The mouse's back/forward buttons step through the folder - this time without the stall

- The feature tried to ship in 5.6.6 and was withdrawn before that release. Reading those buttons needs
  a low-level mouse hook, and a low-level mouse hook is called on the input thread of **the whole
  desktop**. The first version did the shell work (finding the folder view, moving its selection) and a
  log write right there, so every application's mouse felt heavy and the app itself hung. That is what
  the 5.6.6 test build showed, and it was my mistake, not a limitation of the idea.
- The hook now only decides: a few field reads, and the step is handed to a pool thread - the same
  place the selection reader already uses shell COM from. Its body is also wrapped so it can never
  throw into the OS, and consuming the press is the only thing it does that anything else can observe.
- With that in place the hook is installed for every preview again, because the preview window never
  takes focus: without it Windows hands the buttons to the folder window, whose own back/forward then
  navigates instead.
- The press now belongs to the preview wherever it is: over the preview window itself, or over the
  folder window the preview came from (a low-level hook sees the press either way, so a press that
  reached the hook undecided was simply being handed on - and the folder window navigated). A press
  over anything else keeps its own back/forward.
- The buttons are crossed over on purpose, by request: **back steps to the next file, forward to the
  previous one**. The step itself still goes through the folder's selection, so the highlight in the
  folder window follows.
- Connection: the step goes through Explorer's selection (`IFolderView::SelectItem`, the path
  `Scripts/probe-explorer-selection.ps1` validated), so the highlight in the folder window follows and
  the preview switches through the same "follow the selection" route the arrow keys use. The Shell does
  not wrap around, so the ends are ends.
- `<MouseButtonNavigation>` (`True` by default) turns the feature off on its own, without touching
  anything else.
- Verified: the app stays responsive while the buttons are pressed over a live preview (five presses,
  no stall), the press over the preview steps and the press over the folder window steps too - the
  folder window itself stays where it was - while a press over the desktop is let through and logged
  with the window it landed on (`ql-smoke/verify-mouse-buttons.ps1`).

## QuickLook-Next 5.6.6

### Image preview: a real magnifier

- **8x instead of 3x.** The wheel used to stop at 3x of the *decoded* pixels, and because a large
  image is decoded below its real size (see `DecodePixelLimit`) while the badge reports the zoom
  against the file, the ceiling a user saw was 150% - measured on an 8100x8100 photo, and not enough
  to read a detail.
- **The same notch wherever it starts.** The fit-to-window and 1:1 landmarks used to snap the factor
  straight onto them, so one notch could jump from a large image's 0.3 fit all the way to 100% while a
  picture already sitting near 1:1 barely moved - the same gesture felt different from picture to
  picture. A notch now steps towards a landmark and lands on it only when it was heading there
  (`ImageZoom` in QuickLook.Common, unit tested).
- **Magnifying past the loaded detail decodes the file again.** The native provider decodes at the
  size the window asked for and then scales that placeholder up to its cap, which is the other half
  of why magnifying went soft: the pixels being magnified had never been decoded. Zooming in now
  re-decodes at the size actually being looked at - debounced by 250 ms so a flick of the wheel does
  not decode once per notch, bounded by the file's own size, and with the geometry untouched (zoom,
  fit and scroll stay where they were). It writes `Image detail decode: ...` to the log, so a bug
  report can say whether it ran.

### Verification

- Unit tests **133/133** (nine new ones for the zoom rules); build clean, 0 warnings.
- The zoom cap and the uniform stepping were checked on real wheel input locally; the detail decode
  logs `Image detail decode: ...`, so its first real run is easy to confirm.

### Not in this release

- Stepping through the folder with the mouse's back/forward buttons was implemented and then
  withdrawn before the release: reading the buttons needs a low-level mouse hook, and doing shell COM
  work inside that hook stalls mouse input for the whole desktop. The queued redesign is being
  verified before it is enabled.

## QuickLook-Next 5.6.5

### A tray menu that reads like a context menu, and a real checkmark

- The menu is sized to its content, and the content had grown: the low memory group's header spelled out
  "Release after 90 seconds", which on its own made the whole menu about 100 DIP wider than it needed to
  be. Group headers carry a short value now ("Low memory mode: 90 s"), rows are 28 DIP instead of 32, and
  the panel padding, icon column and text insets are a little tighter. Measured on the same machine:
  **712x922 -> 510x730** pixels (356x461 -> 255x365 DIP), i.e. the range a Windows context menu lives in.
- **Fixed a visual bug the screenshots turned up:** the tick on a checked submenu row - "Follow System"
  in the theme flyout, the wait in the low memory flyout - was drawn as a light square, because `\uE73B`
  is not a checkmark in Segoe MDL2 Assets. It uses the real CheckMark (`\uE73E`) now.
- The way out to upstream's wiki moved from the end of the catalogue list to the top of the panel, on the
  right of the tabs, so it is visible in both views: **More plugins ↗** (the arrow says the page opens in
  the browser). Group entries were shortened to match - "Off (keep warm-up)", "Never (like normal mode)" -
  so a flyout stays narrower than the menu that opens it.
- Carries the fix from the branch that 5.6.4 did not include: the wiki link is offered even when the
  catalogue came back empty, which is exactly the offline case where it is the only way to find a plugin.
- Unit tests 124/124. The built menu, its flyout and the panel were captured and inspected - the square
  tick above was found that way.

## QuickLook-Next 5.6.4

### A shorter tray menu

- **The low memory mode is one control now.** It used to be two items that depended on each other - a
  checkbox in Options and a separate "release memory" group - which meant the second was meaningless
  while the first was off. The menu group "Low memory mode" carries the whole state in its header
  ("Low memory mode: Release after 90 seconds") and offers the alternatives in its flyout: off,
  release after 90 seconds / 5 minutes / 15 minutes / 1 hour, or never.
- **"Never" is still there, and it is not the off state.** The startup warm-up stays off, but because
  the parked preview window is kept, previews are warm from the first one onwards - from the second
  preview on the mode behaves like the normal mode, with the memory the normal mode keeps. The setting
  pair behind the menu is unchanged, so existing choices keep working and nothing is migrated.
- **"Find new plugins" is gone from the tray menu.** Since 5.6.0 the plugin manager's Browse view lists
  43 plugins and installs them in a click, so the tray entry that opened a browser was a second, worse
  version of it. What is left of it - the older and rarer plugins on upstream's wiki that the catalogue
  does not carry - is now a link at the end of that list: "Browse all plugins on the web (upstream
  wiki)". The tray menu keeps one entry, "Manage Plugins...".
- The notification when the mode is switched on now depends on what was chosen: the wait variant says
  the memory comes back after the wait, the "never" variant says the parked window is kept and previews
  stay warm.
- Unit tests 124/124.

## QuickLook-Next 5.6.3

### The low memory mode finally gives the memory back

- 5.6.2 made previewing fast again in this mode, but the memory itself never came back: after a single
  preview the process sat at ~202 MB (5.6.1) or ~205 MB (5.6.2) and stayed there. The mode's promise -
  "the app is not holding a preview stack while I am not previewing" - only held until the first
  preview, which is not a real user state.
- Why it cannot be done in-process: after one preview the **managed heap is about 9 MB**, while the
  private bytes are ~135 MB above the cold baseline. The preview loads native modules that stay loaded
  for the life of the process - ImageMagick (~23 MB), and the GPU driver's shader compiler (~74 MB when
  WPF renders on the GPU) - and nothing can unload them while the process lives. Software rendering
  avoids the GPU half (measured peak 206 -> 93 MB) but that trades away rendering smoothness, so it
  stays a separate setting instead of being forced on.
- So the release is a restart: once the mode has been idle for the wait the user picked, the tray
  process starts itself again with `/autorun` (silent - no "started" notification) and comes back at
  the cold baseline.
- **The wait is the user's choice** (tray menu → *Release memory*): 90 seconds (default), 5 minutes,
  15 minutes, 1 hour, or never. A short wait gives the memory back sooner; a long one keeps previews
  quick for as long as the user is likely to come back. `0` switches the release off.
- Measured end to end on one machine with the default 90 s: 67 MB before the preview, 202 MB while
  previewing, and **69 MB** after the release, with the process id changing as expected. The restart is
  logged (`Low memory mode: restarting to release the preview footprint`).
- The restart is skipped whenever something is on screen (a panel, a dialog, the update prompt), so it
  cannot interrupt the user; when it is skipped the parked window is released instead and the next
  preview opens a new session.
- Unit tests 122/122 (seven new ones for the wait options and the configurable timeout).

## QuickLook-Next 5.6.2

### Fixed: the low memory mode made every preview slow

- The preview window is destroyed and rebuilt on every close, and the first `Show()` of a window costs
  about 200 ms (HWND creation, layout, the DWM/WCA backdrop, the WPF render stack). The window warm-up
  exists to pay that while nobody is waiting - and it runs *inside that rebuild*. The low memory mode
  skipped it outright, so every window rebuilt after a close was cold and **every** preview paid the
  cost. Measured on one machine, previewing the same image with each preview closed before the next:
  **325 ms on every preview after the first**, against 120 ms with the warm-ups on. It never came down,
  which is exactly "the second preview is slow and the rest never catch up".
- The five-year-old claim in the code that this cost is "paid once, on the first preview of each kind"
  was wrong about that half, and is corrected.
- The window warm-up follows the preview session now: nothing is warmed until the user previews
  something, so the mode still idles at its baseline; every window rebuilt while they keep previewing
  is warmed off-screen; and 90 s after the last preview the parked window is released and a collection
  is triggered.
- Measured after the fix, same machine and same script: 751 / **117 / 117 / 115 / 120 ms** - from the
  second preview on, the same as the normal mode.
- The memory half was measured too, because a fast fix that keeps 50 MB forever would be no fix at
  all: idle before any preview 66 MB, just after a preview 205 MB, and **148 MB** after the 90 s idle.
  For comparison 5.6.1, which never releases its warm window, stayed at **202 MB**. The remaining
  ~80 MB is the plugin assembly, its native library and the JIT work, which no mode gives back.
- New `PreviewSession` holds the rules - pure, no clock, no UI - with nine unit tests. Unit tests
  116/116.

## QuickLook-Next 5.6.1

### The plugin list keeps itself current

- The catalogue is refreshed once in the background on every start, so opening the panel shows the
  current list rather than whatever was downloaded last time. It is one ~30 KB request; a failure
  leaves the cached list untouched, the hidden test switches skip it (they stay hermetic), and turning
  the automatic update check off turns this off with it.
- In the Browse view the footer button says **Refresh Index** now and re-reads the published list -
  the Installed view keeps "Refresh", which re-scans the plugin folders. The status line reports how
  many entries came back, so a manual refresh is visibly a refresh and not a no-op.

## QuickLook-Next 5.6.0

### The plugin panel can browse and install third-party plugins now

- The plugin manager has a second view. **Browse** lists the plugins the upstream wiki points at - 43
  of them today - with their publisher, version, size and description, and installs one with a single
  click. No more hunting for a `.qlplugin` in a browser and previewing the file to install it.
- Nothing is mirrored here: every row points at the file its own author publishes. The catalogue is
  one 30 KB JSON file in this repository (`plugins/index.json`), regenerated with
  `Scripts/build-plugin-index.ps1` from the wiki plus the GitHub API.
- **Every entry is pinned to exact bytes.** The catalogue records the size and SHA-256 of the release
  asset; the download is checked against both before a single file is written, and a mismatch aborts
  the install and deletes the download. An entry is dropped unless its URL is https on a GitHub host,
  its size is plausible and its hash is complete. GitHub only reports a digest for assets uploaded
  after it started doing so, so the generator downloads and hashes the older ones itself - 15 of the
  43 needed that.
- A package only ever installs into the folder its own metadata names, and that name has to be a
  `QuickLook.Plugin.*` namespace, so a package cannot pick its own destination. Upgrading over a
  plugin the app has loaded parks the old folder as `*.uninstalled`, exactly like an uninstall does.
- The confirmation shows the publisher, the source repository and the size before anything is
  downloaded, and offers a restart when the install finishes.
- Hidden switch `/test-plugin-catalog` writes what the live list returns
  (`<smokeDir>\plugin-catalog.txt`), and nine new unit tests cover the trust boundary: which entries
  are allowed through and which folder an install may target.

## QuickLook-Next 5.5.1

### English-first repository, and English where a translation is missing

- The repository reads English now, not just the README: this changelog, the three research notes
  under `docs/`, every script (`test.ps1`, `bench.ps1`, `Scripts/*`) and the comments that were still
  Chinese in the C#/XAML sources. The Chinese changelog and README live on as
  `CHANGELOG.zh-CN.md` and `README.zh-CN.md`, and the Chinese screenshots moved to
  `docs/screenshots/zh-CN/`.
- The same problem existed in strings users actually see: the update dialog, the download progress
  panel, the "WebView2 failed to initialize" notice, the "this document cannot be read" pages
  (Office and Markdown), the DbViewer password prompt and the font previewer all carried Chinese
  **failsafe** text. When a translation key was missing, an English user got Chinese - the update
  path was exactly the bug reported against 5.0.1. Those fallbacks now mirror the `en` block of
  `Translations.config`.
- Deliberately still Chinese: the language packs themselves (`Translations.config`, so the Chinese UI
  keeps working), the usage note packaged as `Readme.txt`, and the OCR test data (it exists to test
  Han word joining and full-width punctuation).
- No behaviour change elsewhere: build is clean (0 warnings, 0 errors) and the unit tests are 94/94.

## QuickLook-Next 5.5.0

### Mixed-DPI placement is testable now, not just "trusted"

- The 9/10 placement rule moved out of `ViewerWindow` into the pure helper
  `QuickLookNext/Helpers/WindowPlacement`, so mixed-DPI geometry can be unit tested without a second
  screen. Four new tests use the geometry from the #827 report (4K at 250% + 1080p at 100%),
  including "clamp the size to the screen, then place it".
- A real edge case came out of those tests: the right/bottom anchors position the window from the
  *old* edge, so a window that grows a lot was pushed off the opposite side (measured: 72 px off the
  left edge on a 250% panel). Placement now pulls the result back inside once more; it is a no-op
  whenever the window fits.
- New hidden switch `/test-monitor-refit`: runs the same sizing and placement functions once per
  screen and writes `monitor-refit.txt` (pixel bounds and work area, scale, DIP size, a fitted
  sample image, a clamped oversized window, and the resulting position with `inside=true/false`).
- The package usage note is `Readme.txt` now (Latin name like every other file in the archive).
- Unit tests 94/94; the single-screen baseline is unchanged (6000×4000 image still lands at
  `2308×1540 @(382,190)`), so the refactor is behaviour-preserving.

## QuickLook-Next 5.4.0

### Plugin manager: search box

- Opens with the caret in the search box; typing filters name and description, the status line
  reports "3 of 25 shown", and Esc clears the filter first and closes the panel second.
- Tab cycles inside the panel, which is a visible keyboard focus ring now.

### Fixed: the top bar blinked while the pointer rested on it

- The show animation used to start a "hide after 1 s" when it finished while a 100 ms poll re-showed
  the bar, so a parked pointer made it pulse; measured with the diagnostic log: one show and zero
  hides over 6 s, then one hide after the pointer left. The rule lives in `Helpers/TopBarVisibility`.

### Accessibility

- Reduced motion is honoured (`SystemParameters.ClientAreaAnimation` gates the caption fade, the
  content fade and the window show transition; the busy spinner is information and stays).
- Icon-only caption buttons carry an `AutomationName` from their tooltip; panel buttons get one from
  their label because a custom template hides the content text from assistive tech.

### Housekeeping

- The four hand-drawn panels (update prompt, download panel, data & cache, OCR) share one button
  template in `Helpers/PanelStyles` instead of four copies with three different hover treatments.
- Unit tests 90/90.

## QuickLook-Next 5.3.0

### Readability on any wallpaper

- The tray menu keeps its 30% WCA acrylic; the surfaces that are *read* (plugin manager, update
  prompt, download panel, data & cache, OCR) use a 45% panel tint plus a content plate, and the
  secondary text colour was raised because it used to assume a solid background.
- When Windows' transparency effects are off these panels fall back to a solid surface instead of
  becoming a 30-45% tint with no blur.

### Preview caption bar

- A theme-aware gradient scrim behind the bar (the image viewer switches the glass off, so white
  icons used to float on the picture), single-glyph toggles whose active state is the accent colour,
  a hairline between file actions and window actions, and a title with a secondary prefix.

### Plugin manager and tray menu

- A glyph per plugin family instead of 25 identical puzzle pieces; the per-row "Built-in" badge is
  gone (the header counts them); plugins without a version no longer print `0.0.0.0`; the list sits
  on a content plate.
- The tray menu icon column is a fixed 16 px grid, and the version at the top is no longer dimmed.
- Unit tests 87/87.

## QuickLook-Next 5.2.0

### Low memory mode (tray menu → Options)

- The two startup warm-ups (the off-screen preview window and the per-family preparation) are now a
  switch. Measured idle memory: 64 MB with both off, 112-118 MB with the window only, 169-179 MB by
  default; the warm-ups buy ~200 ms on the first preview and 100-200 ms per family.
- `WarmUpPreviewFamilies` and `WarmUpFamilyCount` remain available for manual tuning, documented in
  `OPTIONS.md` with the measurements.

### Fixed: the preview did not re-measure its content after the window changed screens

- The plugin's own "fit to the screen" question is asked again whenever the window lands on another
  monitor or the resolution/scaling changes (`ContextObject.RefitToHostDesktop`), then clamped to
  that screen; a size the user dragged wins, and fixed-size plugins are unaffected.
- WebView2: a Chromium control keeps the scaling it was created with, so a scaling change now
  discards parked controls and the visible panel rebuilds (upstream #1956).

### Fixed: circled numbers are no longer reported as wrong digits

- The engine cannot read ①-⑤ or ❶-❺ at all (measured), but it used to report a filled ① as `0`; a
  lone `0`/`O`/`o` in a disc-shaped box is now dropped as an unreadable list marker. `/test-ocr`
  reports a `filtered=` count.
- Unit tests 87/87.

## QuickLook-Next 5.1.0

### OCR: mixed-language images no longer lose whole lines

- Lines are merged per engine: candidates are grouped by vertical position and each group keeps the
  text that scored best, so a bilingual page keeps both languages (measured: 2 lines/67 characters
  before, 3 lines/89 characters after).

### OCR: small images are enlarged before recognition

- A picture whose longest side is under 1000 px is enlarged 2× first (a 14 px Chinese line went from
  `138 佣佣 1 1 1 1` to the correct `13800001111`); larger pictures are untouched and recognition
  stays at ~1.1 s.

### Fixed

- A preview request from Explorer could be dropped silently when it hit the gap between two pipe
  connections; it retries four times (~3 s) before falling back to a message box.
- The preview warm-up no longer writes its diagnostic file on every start (same always-true guard as
  the update prompt below).

### Improved

- The diagnostic log rotates at 1 MB (one previous file is kept) and the data & cache panel can
  clear it.
- Unit tests 78/78.

## QuickLook-Next 5.0.11

### Fixed: Chinese images came out as gibberish — OCR picks the right engine now

- Every installed engine is tried and the answer whose characters belong to that language's script
  wins (own script +10, foreign -1, digits and punctuation neutral), so a Chinese page is no longer
  handed to the English engine (measured: 33 characters of nonsense before, 257 correct Han
  characters after).
- Chinese is no longer joined with a space per glyph, so copying gives "不要去回应负能量" instead
  of "不 要 去 回 应".

### Fixed: the update prompt closed itself after a few seconds

- The self-answering test hook decided "am I being tested?" from "does a test directory exist?",
  and that value is always true, so the shipping prompt was closed by its own timer. The hook is
  driven by its dedicated switch now, and the startup diagnostic reports whether it is armed.

### Improved

- "Extract text" moved from the More menu onto the toolbar (image previews only).
- Unit tests 69/69.

## QuickLook-Next 5.0.10

### Fixed: the preview window spanned several monitors (upstream #827)

- The size a plugin asked for was measured against the monitor of the foreground window while the
  viewer placed the window on the monitor it was on, so a size measured on one screen was scaled
  into pixels on another and overflowed.
- The host now hands the plugin the target screen before `Prepare`, clamps every plugin-derived
  size to the screen the window is about to be placed on (a size the user dragged is left alone),
  and re-fits the window on a DPI change. The arithmetic lives in `PreviewWindowSizing`.
- Unit tests 60/60; the single-screen result is unchanged (`2308×1540 @(382,190)` for a 6000×4000
  image), and `/test-preview-diag` records every placement.

## QuickLook-Next 5.0.9

### Fixed: an unplayable video crashed the whole app

- `MediaFailed` is raised on the player's own thread and touched the visual tree directly, so a
  damaged file, a 0-byte file or a container without a decoder took the process down; all UI work
  now runs on the window's dispatcher and the user gets "This video could not be played" (upstream
  #1768).

### Video robustness sweep

- A 22-sample matrix (containers, codecs, 4K, long, portrait, rotated, VFR, no audio, audio-only,
  non-ASCII paths, truncated, 0-byte) run end to end: 22/22 render, no crashes, the two deliberately
  broken files fail gracefully and log. Tools ship with the repo (`Scripts/make-video-matrix.ps1`,
  `Scripts/run-video-matrix.ps1`) and the record is in `docs/research-video-matrix.md`.

## QuickLook-Next 5.0.8

### Text recognition for images (OCR, upstream #1608)

- "Extract text (OCR)" in the preview's More menu uses the OCR engine Windows already ships
  (`Windows.Media.Ocr`) and shows the result in a selectable, one-click-copy panel.
- Lines are preserved (the engine's `Text` joins everything with spaces), decoding is bounded
  (10000 px per side, 16 MP total, EXIF orientation respected), and the feature lives in the app
  because the image plugin does not carry the WinRT projection.
- `/test-ocr` with `QL_TEST_OCR_FILE` writes the result to `<smokeDir>\ocr.txt`.
- Unit tests 48/48.

## QuickLook-Next 5.0.7

### Data & cache: see the footprint, clear the rebuildable caches (upstream #1933)

- The tray menu's "Data & cache…" shows the WebView2 caches, the leftover update files, settings,
  logs and the WebView2 profile side by side with a total.
- "Clear cache" deletes only the whitelist (shader/web caches, update leftovers); sign-in data,
  settings, statistics and logs survive, files in use are reported instead of failing.
- Unit tests 44/44.

## QuickLook-Next 5.0.6

### Huge-image protection, part two: the coordinate space follows the decoded size

- Zoom, the badge and the "100%" reset are computed in the space the image was actually decoded in,
  not the original pixel size (peak private bytes for a 64 MP image: 1705 → 1156 MB).

## QuickLook-Next 5.0.5

### Reverted: the preview window no longer remembers its size across runs

- Remembering it forced one aspect ratio onto every later file and produced letterboxing or empty
  space; the size is back to "remembered for this session only".

### Huge-image protection (upstream #1054)

- Decoding is capped at 40 MP by default (configurable per plugin as `MaxDecodePixels`), which takes
  the private-bytes peak for a 64 MP image from 1.2-1.7 GB down to about 1.2 GB.

## QuickLook-Next 5.0.4

### Preview window remembered its size (withdrawn)

- This release remembered the preview window size across runs (including video previews). It was
  withdrawn because it made every later preview inherit that size and aspect ratio.

## QuickLook-Next 5.0.3

### Menu surfaces settled at 30% opacity

- The accent tint went to 30% with no extra brush coverage. Measured surface luminance over a bright
  wallpaper: 10% → 113, 20% → 104, 30% → 96, 40% → 87, 60% → 70, 90% → ~52; 30% keeps the wallpaper
  readable while the menu still reads as a surface.

## QuickLook-Next 5.0.2

### Menu surfaces back to WCA acrylic

- The Windows 11 host backdrop of 5.0.0/5.0.1 read as a fully transparent pane on screen, so the
  menu-like surfaces (tray menu, plugin manager, update prompts) went back to
  `ACCENT_ENABLE_ACRYLICBLURBEHIND` with the app's own tint.

## QuickLook-Next 5.0.1

### Update dialog follows the UI language, sizes are formatted

- The new `Update_*` strings were only added to zh-CN/zh-TW, so English UIs fell back to the Chinese
  failsafe; the whole dialog is translated now.
- Download sizes are formatted ("12.3 MB") instead of printing the raw double
  ("60.12675467123377 MB"), and small values stay in KB so the first moments of a download still
  show movement.

## QuickLook-Next 5.0.0

### Menu surfaces moved to the Windows 11 host backdrop

- The tray menu, plugin manager and update dialogs switched to `ACCENT_ENABLE_HOSTBACKDROP` with a
  lighter tint (later reverted in 5.0.2/5.0.3), and the acrylic material was reworked around it.


## 4.6.0

- Add `.resources` (.NET binary resources) support to TextViewer
- Add Greenfish Icon Editor Pro document support (`.gfie`, `.gfi`) to image viewer
- Add Excalidraw support to image viewer [#1955](https://github.com/QL-Win/QuickLook/issues/1955)
- Add binary viewer plugin [#290](https://github.com/QL-Win/QuickLook/issues/290)
- Add database viewer plugin for [LiteDB](https://github.com/litedb-org/LiteDB) v5, SQLite and encrypted SQLite support
- Add prefetch viewer plugin for `.pf` file support
- Add FilePilot preview integration by @Andrey Semjonov [#1949](https://github.com/QL-Win/QuickLook/issues/1949)
- Add AsciiDoc support to markdown viewer (`.adoc`, `.asciidoc`, `.asc`, `.ad`)
- Add Jupyter Notebook support to markdown viewer (`.ipynb`)
- Add reStructuredText support to markdown viewer (`.rst`, `.restructuredtext`)
- Add configurable keyboard shortcuts to toggle TOC visibility for markdown viewer [#1934](https://github.com/QL-Win/QuickLook/issues/1934)
- Add option to disable window show transitions `<ShowWindowTransition>False</ShowWindowTransition>`
- Add `.winmd` to PE viewer supported extensions
- Add HTTP (`.http` and `.rest`) syntax highlighting
- Add `.pyi` extension to Python syntax highlighting
- Add RViz `.rviz` in YAML highlighting extensions
- Add COM wrappers and out-of-proc preview host [#1929](https://github.com/QL-Win/QuickLook/issues/1929)
- Add `.vdproj` highlighting definitions support
- Add versioned `.so` files support in ELF viewer
- Prepare building for ARM64 [#1872](https://github.com/QL-Win/QuickLook/issues/1872) but NOT READY
- Improve acrylic tint opacity and color values [#1912](https://github.com/QL-Win/QuickLook/issues/1912)
- Add magic number checks to support image files without an extension [#1868](https://github.com/QL-Win/QuickLook/pull/1868)
- Add option to close preview when losing focus [#484](https://github.com/QL-Win/QuickLook/issues/484) (Experimental)
- Add auto-terminate QuickLook-Next.exe before install/upgrade/uninstall
- Add `.csv`, `.tsv` and `.psv` rainbow highlighters support
- Add `.jsonc` extension to JSON syntax highlighters support
- Add `.hxx` extension to C++ syntax definitions
- Add `.sc` extension to Scala syntax definitions
- Add `.csh`, `.fish`, `.nu` extensions to ShellScript syntax
- Add `.es6` and `.pac` extensions to JS syntax
- Add `.jav` extension to Java syntax
- Add Clip Studio Paint file .clip support [#1937](https://github.com/QL-Win/QuickLook/issues/1937)
- Add F5 shortcut key for Reload [#1922](https://github.com/QL-Win/QuickLook/issues/1922)
- Add `FocusWindowOnOpen` option for window focus on open [#1695](https://github.com/QL-Win/QuickLook/issues/1695)
- Improve markdown to support frontmatter (YAML Metadata) [#1920](https://github.com/QL-Win/QuickLook/issues/1920)
- Improve tray initialization of ContextMenu
- Add `.msp` installer support for app viewer
- Add `.m3u` and `.m3u8` highlighting definitions support
- Add ShellScript syntax extensions for `.bashrc`, `.bash_profile`, `.bash_login`, `.profile`, `.bash_logout`, `.zshrc`, `.zprofile`, `.zlogin`, `.zlogout`, `.dashrc`, `.kshrc`, `.mkshrc`, `.ashrc` and `.shrc`
- Add IDMan (Internet Download Manager) support instead of [QuickLook.Plugin.IDManViewer](https://github.com/emako/QuickLook.Plugin.IDManViewer)
- Support search panel in CSV viewer [#1824](https://github.com/QL-Win/QuickLook/issues/1824)
- Add ShellScriptDetector and register in FormatDetector
- Add Graphviz (`.gv` and `.dot`) support for image viewer
- Add draw.io (`.drawio` and `.dio`) support for image viewer
- Add Clip Studio Paint (`.clip`) support for image viewer
- Support localization for CSV viewer search panel
- Add extension filter helper and integrate checks
- Improve extension parsing and add balcklist for .insv [#1802](https://github.com/QL-Win/QuickLook/issues/1802)
- Add icon font preview mode to FontViewer
- Add `.jsonld` to JSON syntax extensions
- Use `.invalid` domain to speed up CHM page loading
- Support DeskBox 3rd-party program
- Improve update notification message [#1961](https://github.com/QL-Win/QuickLook/issues/1961)
- Upgrade MSVC PlatformToolset to v145
- Update dependencies and add System.IO.Compression
- Add recycle bin images and use embedded icons on Win10+
- Disambiguate `.pl` files with Prolog/Perl detectors
- Add Perl syntax highlighting support
- Add Objective-C++ syntax highlighting (Dark/Light)
- Add `.phtml` and `.ctp` to PHP syntax extensions
- Include `.ndjson` in JSONL highlighting extensions
- Add `.dsql` extension to SQL syntax
- Add NuGet (`.nupkg` and `.snupkg`) support for AppViewer
- Add setting to auto-unblock Protected View [#1832](https://github.com/QL-Win/QuickLook/issues/1832)
- Add built-in plugin support for `.chm`
- Add PlantUML preview support for image viewer
- Add `.pyz` to supported archive extensions
- Add [ISON](https://github.com/ISON-format/ison) syntax definitions support for `.ison`
- Add `.DS_Store` and `Thumbs.db` support for archive viewer
- Add options of the font and font size used in the text viewer [#1930](https://github.com/QL-Win/QuickLook/issues/1930)
- Add Inno Setup syntax definitions support for `.iss` and `.isl`
- Add built-in dump plugin for minidumps (`.dmp`, `.dump`, `.mdmp`, `.hdmp` and `.minidump`)
- Support HW/SW (hardware acceleration) decoding toggle to video viewer [#1928](https://github.com/QL-Win/QuickLook/issues/1928)
- Support localization for video viewer
- Add `.psd1` and `.psm1` to PowerShell syntax extensions
- Add Roff (`.ms`, `.man`, `.roff`, `.tmac`, `.me` and `.troff`) syntax highlighting support
- Add `.gitconfig` to INI syntax extensions
- Add Graphviz (`.dot` and `.gv`) syntax definitions
- Improve JSON syntax highlighting color
- Fix oftentimes doesn't trigger [#1903](https://github.com/QL-Win/QuickLook/issues/1903) [#1483](https://github.com/QL-Win/QuickLook/issues/1483)
- Fix CSV auto-scroll bug on large files with virtualization enabled
- Fix fullscreen behavior for window dragging and window corners for Windows 11
- Fix the busy decorator foreground color error in dark mode
- Fix rendering lag caused by excessively long lines by truncating and sanitizing them in text viewer
- Fix twice space after Alt+Tab to explorer window [#1939](https://github.com/QL-Win/QuickLook/issues/1939)
- Fix FontViewer preview width sizing

## 4.5.0

- Update LAVFilters to `0.81.0` [#1362](https://github.com/QL-Win/QuickLook/issues/1362) [#1855](https://github.com/QL-Win/QuickLook/issues/1855) [#1863](https://github.com/QL-Win/QuickLook/issues/1863)
  > A possible side effect is that users with older GPUs or without the latest VC++ Redistributable installed may experience video playback failures.
  >
  > Nevertheless, QuickLookNext has chosen to continue with an up-to-date update strategy.
  >
  > If you encounter any issues, you can refer to [#1362](https://github.com/QL-Win/QuickLook/issues/1362) and consider downgrading your LAVFilters version.

- Improve LRC handling by merging duplicate timestamps [#1858](https://github.com/QL-Win/QuickLook/issues/1858)
- Improve the translation of Simplified Chinese by [@stxttkx](https://github.com/stxttkx)
- Add support for the `WindowBackdrop` option (Auto/None/Mica/Acrylic/Tabbed/Acrylic10/Acrylic11)
- Add PKCS7 extensions to supported file types (`.p7s` and `.pkcs7`)
- Add support Fortran95 (`.f90`, `.f95`, `.f03`), GDScript (`.gd`), Diff (`.patch`, `.rej`), Razor (`.cshtml`, `.razor`), ActionScript (`.as`, `.mx`), Assembly (`.asm`), Ada (`.ada`, `.ads`, `.adb`), AutoHotkey (`.ahk`), Rhai (`.rhai`), C++ ( `.cu`, `.cuh`, `.hip`), Python (`.pyx`), PlantUML (`.puml`, `.plantuml`, `.pu`, `.uml`, `.iuml`, `.wsd`), Zig (`.zig`), Moji (`.moji`), GraphQL (`.graphql`, `.gql`, `.gqls`), Mermaid (`.mmd`, `.mermaid`), KQL (`.kql`), PromQL (`.promql`), JSON Lines (`.jsonl`), ANTLR, Boo, Ceylon, ChucK, Clojure, Cocoa, CoffeeScript, Cool, and others syntax highlighting, including the dark mode theme
- Add support Chromium `.pak` viewer and file extraction
- Add `.axml` extension to XML syntax highlighting
- Add `.cursorignore` extension to GitIgnore syntax
- Add support for Python `.whl` and `.egg` archives
- Add support `.psv` parsing in CsvViewer
- Add Mermaid (`.mermaid`) support and `.mmd` detection [#1893](https://github.com/QL-Win/QuickLook/issues/1893)
- Add plugin icon registration and include `QLPlugin.ico` designed by [@Shomnipotence](https://github.com/Shomnipotence)
- Add DICOM image support to ImageViewer plugin [#1866](https://github.com/QL-Win/QuickLook/issues/1866) `This is not a long-lasting built-in plugin`
- Add Romanian translation by [@Laszlo19](https://github.com/Laszlo19)
- Add F11 full screen toggle support [#253](https://github.com/QL-Win/QuickLook/issues/253)
- Fix markdown not supporting absolute resource paths
- Fix option `<UseTransparency>False</UseTransparency>` not taking effect in Windows 10 [#1542](https://github.com/QL-Win/QuickLook/issues/1542)
- Fix loop toggle resuming paused video playback [#1852](https://github.com/QL-Win/QuickLook/issues/1852)
- Fix unhandled Exception with XLSX and CSV files in OfficeViewer resize with `RPC_E_CANTCALLOUT_ININPUTSYNCCALL` [#1854](https://github.com/QL-Win/QuickLook/issues/1854)
- Fix command line relative path resolution [#1857](https://github.com/QL-Win/QuickLook/issues/1857)
- Fix taskbar icon intermittently missing after Explorer restart [#1864](https://github.com/QL-Win/QuickLook/issues/1864)
- Fix `{Desktop composition is disabled}` exceptions in `GetMonitorColorProfileFromWindow` [#4](https://github.com/QL-Win/QuickLook.Common/pull/4)
- Fix `assimp.dll` not found for win-x64 [#1741](https://github.com/QL-Win/QuickLook/issues/1741)

## 4.4.0

- Add support for `.cnf` files to INI syntax highlighting
- Add support for `.ddeb` Debian debug symbol packages
- Add a **Reload** option to the **More** context menu [#1839](https://github.com/QL-Win/QuickLook/issues/1839)
- Add support for embedded lyrics in music file [#1847](https://github.com/QL-Win/QuickLook/issues/1847)
- Add a certificate viewer plugin to support extensions `.p12`, `.pfx`, `.cer`, `.crt`, `.pem`, `.mobileprovision` and `.certSigningRequest` 
- Add support for Compound File Binary formats (`.cfb` and `.eif` is now supported)
- Add a restart button after plugin installation [#1823](https://github.com/QL-Win/QuickLook/issues/1823)
- Improve XML version attribute detection in `XMLDetector` (e.g. `<?xml version='1.0'?>` is now supported)
- Improve YAML highlighting and support `.clang-format`
- Fix a crash that could occur when shutting down or restarting Windows [#1782](https://github.com/QL-Win/QuickLook/issues/1782)
- Fix JSON detection with UTF-8 BOM present
- Fix tags not displayed due to empty cover art [#1845](https://github.com/QL-Win/QuickLook/issues/1845)

## 4.3.0

- Add Svelte syntax highlighting support
- Add ShowInTaskbar setting to display window in taskbar [#1789](https://github.com/QL-Win/QuickLook/issues/1789)
- Add option to disable automatic update check at startup [#1801](https://github.com/QL-Win/QuickLook/issues/1801)
- Update PowerShell syntax colors in dark theme
- Improve TextViewerPanel UI and usability
- Fix DOpus crash when QuickLookNext runs with different privilege level [#1781](https://github.com/QL-Win/QuickLook/issues/1781)
- Fix volume control exceeding limits during mouse wheel scroll [#1813](https://github.com/QL-Win/QuickLook/issues/1813)
- Fix error in RTF file originating from version 4.2.1 [#1826](https://github.com/QL-Win/QuickLook/issues/1826)

## 4.2.2

- Fix version display issue [#1776](https://github.com/QL-Win/QuickLook/issues/1776)

## 4.2.1

- Fix theme error in MediaInfoViewer plugin [#1775](https://github.com/QL-Win/QuickLook/issues/1775)
- Fix theme error in any theme-changable plugin [#1507](https://github.com/QL-Win/QuickLook/issues/1507)

## 4.2.0

- Add built-in MediaInfoViewer plugin and support it in more menu
- Add 'Copy as path' option to more menu
- Add cross-plugin 'Reopen as' menu for SVG and HTML [#1690](https://github.com/QL-Win/QuickLook/issues/1690)
- Support Point Cloud Data (.pcd) for 3D spatial (Only PCD files with the PointXYZ format are supported, while Color and Intensity formats are not.)
- Support Mermaid diagram rendering in MarkdownViewer [#1730](https://github.com/QL-Win/QuickLook/issues/1730)
- Support .pdn in ThumbnailViewer [#1708](https://github.com/QL-Win/QuickLook/issues/1708)
- Improve CLI performance [#1706](https://github.com/QL-Win/QuickLook/issues/1706) [#1731](https://github.com/QL-Win/QuickLook/issues/1731)
- Set default background to transparent for SVG panel
- Improve UI/UX of font loading
- Add diff file syntax highlighting
- Add Swedish translation [#1755](https://github.com/QL-Win/QuickLook/issues/1755)
- Add .slnx extension to XML syntax highlighting
- Add support for Telegram Sticker (.tgs) files [#1762](https://github.com/QL-Win/QuickLook/issues/1762)
- Add .snupkg and .asar support to archive viewer
- Add .krc file support to TextViewer
- Add UseNativeProvider option [#1726](https://github.com/QL-Win/QuickLook/issues/1726)
- Fix image .jxr error reading from UseColorProfile
- Fix issue where font file stays locked [#77](https://github.com/QL-Win/QuickLook/issues/77)
- Fix font file unicode name is not supported
- Fix extracting cover art will not cause the title to be lost [#1759](https://github.com/QL-Win/QuickLook/issues/1759)
- Fix HelixViewer default height being too large
- Fix long path handling issue in HtmlViewer [#1643](https://github.com/QL-Win/QuickLook/issues/1643)
- Update Batch syntax highlighting colors
- Refactor tray icon to use TrayIconHost
- Refactor to make exe-installer no forked relaunching
- Remove unimportant UnobservedTaskException [#1691](https://github.com/QL-Win/QuickLook/issues/1691)
- Remove configuration `ModernMessageBox`

## 4.1.1

- Add built-in ThumbnailViewer plugin [#1662](https://github.com/QL-Win/QuickLook/issues/1662)
- Add built-in HelixViewer for 3d models [#1662](https://github.com/QL-Win/QuickLook/issues/1662)
- Add FBX model support using AssimpNet [#1479](https://github.com/QL-Win/QuickLook/issues/1479)
- Add `SVGA` and `Lottie Files` animation preview support
- Add MathJax inline math support to Markdown [#1640](https://github.com/QL-Win/QuickLook/issues/1640)
- Add `SubRip Subtitle (.srt) files`, `Protobuf`, `NSIS`, `.gitmodules`, `.dotsettings`, `.gitignore`, `.gitattributes`, `Markdown`, `reStructuredText`, `simple QML syntax`, `.env`, `Configuration (.conf;.config;.cfg)` highlighting [#1002](https://github.com/QL-Win/QuickLook/issues/1002)
- Add dark mode highlighting for `PowerShell`, `Registry`, `C`, `C++`, `Java`, `Rust`, `SQL`, `Ruby`, `R`, `PHP`, `Pascal`, `Objective-C`, `Lisp`, `Kotlin`, `Erlang`, `Dart`, `Swift`, `VisualSolution`, `CMake`
- Add `MakefileDetector`, `CMakeListsDetector for CMakeLists.txt`, `DockerfileDetector`, `HostsDetector for hosts` for text viewer
- Improve QuickLookNext initialization speed
- Optimize JSONDetector with Span
- Set RichTextBox background to transparent
- Revert Add Sandbox detection from 4.1.0 which will call crash

## 4.1.0

- Add built-in AppViewer plugin for `.msi`, `.appx`, `.msix`, `.wgt`, `.wgtu`, `.apk`, `.ipa`, `.hap`, `.deb`, `.dmg`, `.appimage`, `.rpm`, `.aab`
- Add built-in ELF viewer plugin for ELF-type files
- Add reload feature by JSuttHoops but you should enable `AutoReload` option firstly
- New option ProcessRenderMode
- Use format detector feature for TextViewer, only `JSON` / `XML` available now
- Add support more highlighting for `HLSL`, `XML`, `TXT`, `Properties`, `Lyric`, `Log`, `Python`, `JavaScript`, `Vue`, `CSS`, `Go`, `YAML`, `F#`, `INI`, `TypeScript`, `VB`, `SubStation Alpha` and `Lua`
- No markdown resource extraction [#1661](https://github.com/QL-Win/QuickLook/issues/1661) [#1670](https://github.com/QL-Win/QuickLook/issues/1670)
- Support X11 and more JPEG2000 image formats
- Support JXR image but SDR only [#1680](https://github.com/QL-Win/QuickLook/issues/1680)
- Enable window dragging in video viewer panel [#425](https://github.com/QL-Win/QuickLook/issues/425)
- Add SVG support using WebView2 in ImageViewer
- Support RTL for .txt file [#1612](https://github.com/QL-Win/QuickLook/issues/1612)
- Add `Alt+Z` shortcut to toggle word wrap [#1487](https://github.com/QL-Win/QuickLook/issues/1487)
- Improve startup speed [#1521](https://github.com/QL-Win/QuickLook/issues/1521)
- Improve PDF magic detection
- Improve GroupBox UI/UX
- Attempt to fix the crash [#1648](https://github.com/QL-Win/QuickLook/issues/1648) `This is an experimental fix, the idea is to remove the tree to prevent the DUCE command`
- Update font pangram for FontViewer
- Update de translations by King3R
- Manually resolve the assembly fails [#1618](https://github.com/QL-Win/QuickLook/issues/1618)
- Merge OfficeViewer-Native plugin [#1662](https://github.com/QL-Win/QuickLook/issues/1662)
- New option CheckPreviewHandler for OfficeViewer-Native
- Add Sandbox detection
- Revert the DataGrid style of CSV [#1664](https://github.com/QL-Win/QuickLook/issues/1664)
- Remove the WoW64HookHelper from release [#1634](https://github.com/QL-Win/QuickLook/issues/1634)
- Fix share button was not visible in win11
- Fix generic theme resources [#1652](https://github.com/QL-Win/QuickLook/issues/1652)
- Fix old version volume exception [#1653](https://github.com/QL-Win/QuickLook/issues/1653)
- Fix CaptionTextButtonStyle not static anymore
- Fix unsupported ColorContexts in Windows [#1671](https://github.com/QL-Win/QuickLook/issues/1671)
- ~~Fix long path issue [#1643](https://github.com/QL-Win/QuickLook/issues/1643)~~

## 4.0.2

- Support .pcx image [#1638](https://github.com/QL-Win/QuickLook/issues/1638)
- Improve PE parsing with extended buffer size
- Fix flickering [#1628](https://github.com/QL-Win/QuickLook/issues/1628)
- Fix DpiAwareness for PerMonitor [#1626](https://github.com/QL-Win/QuickLook/issues/1626)

- Hide PEViewer Title just like InfoPanel
- Avoid audio cover null exception in xaml

## 4.0.1

- Support more Markdown file extensions [#1562](https://github.com/QL-Win/QuickLook/issues/1562) [#1601](https://github.com/QL-Win/QuickLook/issues/1601)
- Support CLI options [#1620](https://github.com/QL-Win/QuickLook/issues/1620)
- Update pt-BR translations in Translations.config
- Delay initialization of MarkdownViewer
- Make .exe installer use MSI path by default [#1596](https://github.com/QL-Win/QuickLook/issues/1596)
- Fix style issues in the Search Panel [#1592](https://github.com/QL-Win/QuickLook/issues/1592)
- Fix volume control not working [#1578](https://github.com/QL-Win/QuickLook/issues/1578)
- Fix exception when checking for updates [#1577](https://github.com/QL-Win/QuickLook/issues/1577)

## 4.0.0

- Add built-in PE viewer plugin
- Add built-in font viewer plugin
- Update translations
- Update dependent packages
- Add support for Multi Commander
- Add support for both Everything v1.4 and v1.5(a)
- Add "Open Data Folder" and dark mode support to tray menu
- Add "Restart QuickLookNext" option to tray menu [#1448](https://github.com/QL-Win/QuickLook/issues/1448)
- Implement modern message box UI
- Replace icons with Segoe Fluent Icons
- Detect and auto-fix Windows blocking issues [#1495](https://github.com/QL-Win/QuickLook/issues/1495)
- Adjust tray menu position
- Use MicaSetup to create EXE installer
- Fix plugin installer description length limit
- Prevent crash when WMI fails [#1379](https://github.com/QL-Win/QuickLook/issues/1379)
- Show toast when "Prevent Closing" cannot be cancelled [#1368](https://github.com/QL-Win/QuickLook/issues/1368)
- Add support for multi-layer GIMP .xcf files [#1224](https://github.com/QL-Win/QuickLook/issues/1224) for ImageViewer
- Fix .xcf file extension check [#1229](https://github.com/QL-Win/QuickLook/issues/1229) for ImageViewer
- Fix HEIC preview rendering [#1470](https://github.com/QL-Win/QuickLook/issues/1470) for ImageViewer
- Add support for .qoi, .icns, .dds, .svgz, .psb, .cur, and .ani formats for ImageViewer
- Improve animated WebP support (x64 only) [#1024](https://github.com/QL-Win/QuickLook/issues/1024) [#1324](https://github.com/QL-Win/QuickLook/issues/1324) for ImageViewer
- Improve GIF decoding performance [#993](https://github.com/QL-Win/QuickLook/issues/993) for ImageViewer
- Add copy button to image viewer [#1399](https://github.com/QL-Win/QuickLook/issues/1399) for ImageViewer
- Fix SVG rendering error [#1430](https://github.com/QL-Win/QuickLook/issues/1430) for ImageViewer
- Add double-encoding detection [#471](https://github.com/QL-Win/QuickLook/issues/471) [#600](https://github.com/QL-Win/QuickLook/issues/600) for TextViewer
- Improve dark mode rendering for TextViewer
- Catch exceptions from XSHD loader for TextViewer
- Add syntax highlighting for shell scripts [#668](https://github.com/QL-Win/QuickLook/issues/668) for TextViewer
- Add dark mode support for C# syntax highlighting for TextViewer
- Improve support for comic archive formats [#1276](https://github.com/QL-Win/QuickLook/issues/1276) for ArchiveViewer
- Redesign file list with Fluent UI for ArchiveViewer
- Change default background color to blue for CsvViewer
- Fix issue with non-UTF8 CSV encoding for CsvViewer
- Improve rendering and stability for MarkdownViewer
- Add support for password-protected PDFs [#155](https://github.com/QL-Win/QuickLook/issues/155) for PDFViewer
- Enable auto-resizing of the viewer window for PDFViewer
- Fix audio cover parsing error for multiple embedded images for VideoViewer
- Add lyric (.lrc) support for audio files [#1506](https://github.com/QL-Win/QuickLook/issues/1506) for VideoViewer
- Add support for .mid audio format [#931](https://github.com/QL-Win/QuickLook/issues/931) for VideoViewer
- Fix time label overflow in long videos for VideoViewer

## 3.x and earlier

One line per release, newest first. These notes come from the same period as the Chinese archive
([CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md)), which holds the full text.

### 3.43.0

- Download progress in the updater (percentage, size, cancel), and the package gained a
  `Readme.txt` first-run note covering updates, logs and the optional switches.

### 3.42.1

- Performance and memory baselines recorded for the tray process.

### 3.42.0

- Preview warm-up: the formats this user actually opens are prepared in the background right after
  startup, so a first preview feels like the second one (text 289 → 96 ms, image 170 → 100 ms).

### 3.41.0

- Fixed auto-update getting stuck at "downloaded but will not update".
- First preview after login made much faster (the window and the tray icon are built before the
  keyboard hook starts), and the update prompt got the app's own material instead of a stock window.

### 3.40.0

- WebView2 profiles stopped piling up: a stale lock is repaired first, the profile is rebuilt in
  place only if that fails, and the maintenance sweep removes abandoned folders.

### 3.39.0

- The warm WebView2 controller pool was extended to every web-based preview, and the preview window
  gained a caption that behaves like the rest of the app.

### 3.38.0

- Database previews show the window first and fill the grid afterwards.

### 3.37.0

- Font preview switched to native rendering.

### 3.36.0

- WebView2 initialisation failures recover instead of leaving a blank panel.

### 3.35.0

- The update prompt asks "update now / skip this version" instead of downloading on the click, and
  the data location moved to a single folder.

### 3.34.0

- WebView2 controllers are pooled and reused (~300-400 ms saved per web preview).

### 3.33.0

- Following the Explorer selection became event driven instead of a 500 ms poll.

### 3.32.1

- Packaging fix: a copy of `QuickLook.Common.dll` stays in the package root so the 3.31.0 updater
  accepts the new `lib\` layout; behaviour identical to 3.32.0.

### 3.32.0

- Delivery size cut (157.9 MB unpacked, 61.4 MB zipped) with plugin dependency governance, the memory
  diagnostics hook, and fixes found during that verification.

### 3.31.0

- Regression tests and CI, a more reliable plugin match, a cleaned-up plugin contract, a faster
  settings store and update handling.

### 3.30.0

- Plain-text preview loads lazily, cutting idle memory by about 40 MB.

### 3.29.0

- Day-to-day use (mostly PDFs) uses less memory; assorted fixes.

### 3.28.0

- Plugin residency is driven by the recorded usage statistics.

### 3.27.0

- Robustness fixes.

### 3.26.0

- Office previews no longer flash white.

### 3.25.0

- Reverted 3.24.0's "keep the spinner while Office/Markdown parses" (it made opening feel slower);
  parsing stays in the background and the content appears without a spinner.

### 3.24.0

- Smoother previews: Markdown/Mermaid parse in the background and the spinner layer no longer blocks
  input.

### 3.23.0

- Previews stop stuttering (performance work).

### 3.22.0

- Performance and memory work, plus general polish.

### 3.21.0 / 3.20.0

- Visual polish and engineering hygiene (three plus two layout/theme items).

### 3.19.0 / 3.18.0

- Tray menu submenus fixed (they no longer swallow quick clicks).

### 3.17.0 / 3.16.0

- Office preview layout and behaviour reworked.

### 3.15.0 / 3.14.0 / 3.12.0

- The self-rendered Office line, stage by stage: PowerPoint, then Word, then Excel.

### 3.13.0

- Excel preview fixes.

### 3.11.0 / 3.10.0 / 3.9.0 / 3.8.0 / 3.7.0

- A run of visual and performance releases: lighter UI assets, faster startup, and the Fluent-style
  surfaces.

### 3.6.0

- Faster, lighter Markdown preview.

### 3.5.0 / 3.4.0 / 3.3.0

- Memory and package-size reductions, faster cold start, more polish.

### 3.2.1

- Fixes settings and tray menu labels that showed raw keys (translation lookup moved to the program
  root, including the `portable.lock` check).

### 3.2.0 / 3.1.0

- Performance work and the packaging layout, plus restoring the full set of built-in plugins.

### 3.0.5

- Removed a demo Firebase API key from the embedded Excalidraw template (a GitHub secret-scanning
  warning; static rendering never used it).

### 3.0.4

- "Check for updates" downloads the release zip and restarts the app instead of just opening the
  release page (falling back to the page when the folder is not writable).

### 3.0.3

- Submenu clicks right after opening are no longer swallowed by the parent menu.

### 3.0.2

- The update check queries this fork's releases instead of upstream QuickLook's.

### 3.0.1

- The preview window is raised on every open/switch again (the off-screen warm-up made
  `IsVisible` true, which skipped `BringToFront`).

### 3.0.0

- Restored old-plugin compatibility: the plugin contract (`QuickLook.Common`, the
  `QuickLook.Plugin.*` prefix, metadata files and registry associations) went back to the old names,
  so plugins load without recompiling, while the app itself keeps the QuickLook-Next naming.

### 2.0.0

- The rename was completed: `QuickLook-Next.exe`, `QuickLookNext.*` namespaces, `QuickLookNext.App.*`
  pipes/mutexes and the `QuickLookNext.Plugin.*` plugin prefix, isolated from upstream. Settings
  moved to the `QuickLookNext` domain, so themes, language and the user plugin folder start fresh.

### 1.x (1.2.8 - 1.5.0)

- The fork's first line, based on QuickLook Lite 1.2.29: plugin compatibility, the off-screen preview
  warm-up, the tray menu, translation work and the first packaging scripts. 25 releases in this
  range; the detailed notes are in [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md).
