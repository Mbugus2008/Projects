# Matatu Dashboard — design system

The look of the CityHoppa dashboards: a light "console" treatment built on the colours
sampled straight out of the logo. This file is the reference for anyone changing a screen.

- **App**: `Matatu Dashboard.csproj`, ASP.NET Core MVC, `net10.0`
- **Hosted at**: `http://services.trimline.co.ke:8093` / `https://…:8094` (IIS, `MatatuDashboardPool`)
- **Logo asset**: `wwwroot/img/cityhoppa.png` (source: `Matatu/trimline_citihoppa/assets/logo.png`)

---

## 1. Palette — sampled from the logo

The three brand colours below were read pixel-by-pixel out of `logo.png`; the surrounding
neutrals are tints derived from them so nothing on the page is off-brand.

| Token | Hex | Where it came from | Used for |
|---|---|---|---|
| `--primary` | `#006B3F` | logo deep green (`#046F42`) | headings, active nav text, table rules |
| `--primary-ink` | `#00512F` | darkened 20% | metric numbers, button text |
| `--primary-soft` | `#E6F2EC` | 8% green on white | active pill / tab fill |
| `--brand-bright` | `#41B74F` | logo light green (`#41B74F`) | positive deltas, chart series, gradients |
| `--accent` | `#F89422` | logo swoosh orange (`#F89422`) | active underline, warnings, CTA |
| `--accent-ink` | `#B8650A` | darkened 30% | orange text on white (contrast-safe) |
| `--bg` | `#F3F7F4` | green-tinted neutral | page background |
| `--surface` | `#F1F5F2` | | table headers, inset wells |
| `--border` | `rgba(0,107,63,.14)` | | hairline card borders |
| `--border-strong` | `rgba(0,107,63,.30)` | | table header underline |
| `--text` | `#132238` | | body copy |
| `--muted` | `#5F6C7B` | | labels, secondary copy |
| `--faint` | `#8494A6` | | hints, meta |
| `--bad` | `#B42318` | | unrecovered / invalid |
| `--warn` | `#B36A0A` | | partial / attention |

> **Do not** introduce blues or purples. Everything on screen is green, orange or neutral;
> semantics carry the meaning (green = fine, orange = watch, red = bad).

### Re-sampling the logo

```powershell
Add-Type -AssemblyName System.Drawing
$bmp = [System.Drawing.Bitmap]::FromFile('d:\Projects2\Matatu\trimline_citihoppa\assets\logo.png')
for ($y = 0; $y -lt $bmp.Height; $y++) {
  for ($x = 0; $x -lt $bmp.Width; $x++) {
    $c = $bmp.GetPixel($x, $y)
    if ($c.A -lt 240) { continue }
    $mx = [Math]::Max($c.R, [Math]::Max($c.G, $c.B)); $mn = [Math]::Min($c.R, [Math]::Min($c.G, $c.B))
    if (($mx - $mn) -lt 40) { continue }   # skip greys/white
    '{0:X2}{1:X2}{2:X2}' -f $c.R, $c.G, $c.B
  }
}
# then group the output; the peaks are ~#046F42, ~#41B74F and ~#F89422
```

---

## 2. Typography

| Role | Family | Notes |
|---|---|---|
| Body / UI | **DM Sans** 400/500/700 | all copy, labels, table cells |
| Headings | **Space Grotesk** 500-700 | `h1`, panel titles, metric labels |
| Data | **JetBrains Mono** 400/600/700 | metric values, table numerics, period chip, small-caps meta |

All three load from Google Fonts on every page:

```html
<link href="https://fonts.googleapis.com/css2?family=DM+Sans:wght@400;500;700&family=JetBrains+Mono:wght@400;600;700&family=Space+Grotesk:wght@500;600;700&display=swap" rel="stylesheet">
```

Rules of thumb:

- numbers always use `--font-mono` with `font-variant-numeric: tabular-nums` so columns align
- micro-labels are `text-transform: uppercase`, `letter-spacing: .06em`, `font-size: 10-11px`
- never set a metric value below 18px

---

## 3. The menu — top command bar

Every dashboard screen renders `Views/Shared/_DashboardNav.cshtml`. It is self-contained
(markup + `<style>`) because each page is `Layout = null`.

```
┌───────────────────────────────────────────────────────────────────────────┐
│ [logo] CityHoppa   │  Dashboard  Depot Fuel  Fuel Summary …   [ TODAY ]   │
│        DASHBOARDS                                                         │
└───────────────────────────────── brand gradient hairline ─────────────────┘
```

- **Fixed** to the top, `height: 64px` (56px ≤ 820px wide), frosted white
  (`rgba(255,255,255,.88)` + `backdrop-filter: blur(14px) saturate(150%)`).
- A 2px **brand rule** runs along the bottom edge:
  `linear-gradient(90deg, #006B3F 0%, #41B74F 34%, #F89422 68%, transparent 96%)`.
- Navigation links are pills. The **active** one gets a green tint fill, green text and a
  2px **orange underline**.
- The **current period** is a mono chip on the far right (`TODAY`, `YESTERDAY`, `THIS WEEK`…).
- Links carry the current period forward, so switching screens keeps the date range.
- On a phone the wordmark, divider and period chip hide; the link strip scrolls sideways.
- Hidden entirely in `@media print`.

Each page must leave room for it:

```css
body { padding-top: 80px !important; }   /* 68px on narrow screens, 0 when printing */
```

### ⚠️ Specificity trap

`.dash-nav a` is more specific than `.dash-nav-brand`, so the brand link must be targeted as
`a.dash-nav-brand`, otherwise the generic anchor rule forces `display: block` and the logo and
wordmark stack vertically, overflowing the bar.

```css
.dash-nav a.dash-nav-brand { display: flex; align-items: center; flex: 0 0 auto; }
```

### Adding a menu entry

1. Add a tuple to the `pages` array at the top of `_DashboardNav.cshtml`:
   `("tripbook", "Trip Book", Link("/tripbook"))`
2. Extend the `current` sentinel chain below it so the right pill highlights — the chain is
   ordered longest-path-first (`/loading/vehicles` before `/loading`).

---

## 4. Page layout

### Shell

Pages are full-bleed with 18px padding; only the masthead and dashboard grids are constrained.

```css
body {
  padding: 18px;
  background-color: var(--bg);
  background-image:
    radial-gradient(900px 420px at 10% -12%, rgba(0,107,63,.07), transparent 62%),
    radial-gradient(760px 400px at 94% -4%, rgba(248,148,34,.06), transparent 60%),
    linear-gradient(rgba(0,107,63,.035) 1px, transparent 1px),
    linear-gradient(90deg, rgba(0,107,63,.035) 1px, transparent 1px);
  background-size: auto, auto, 44px 44px, 44px 44px;
  background-attachment: fixed;
}
```

The last two layers are a 44px engineering grid — that, plus the sharp 14px radii, is what
makes the light theme read as "console" rather than "flat corporate".

### Hero (Share / Fuel)

- `linear-gradient(135deg, #00512F 0%, #006B3F 44%, #0D8A4D 74%, #41B74F 100%)`, white text,
  `border: 1px solid rgba(0,107,63,.22)`, deep green drop shadow.
- Two columns: narrative + `Fast Read` card. **All grid tracks use `minmax(0, …)`** — a bare
  `fr` cannot shrink below its content and will push the whole page sideways.
- Headline: `clamp(24px, 2.6vw, 34px)`, `max-width: 18ch`, `text-wrap: balance`.
- Page links and period links are pill groups (`inset 0 -2px 0 #F89422` when active).

### Panel

```css
.panel {
  background: var(--panel);            /* #fff */
  border: 1px solid var(--border);
  border-radius: 14px;
  box-shadow: inset 0 1px 0 rgba(255,255,255,.9), 0 18px 40px -34px rgba(0,107,63,.55);
  position: relative;
}
.panel::before {   /* 2px brand rule inset on the top edge */
  content: ""; position: absolute; left: 14px; right: 14px; top: 0; height: 2px;
  border-radius: 0 0 2px 2px;
  background: linear-gradient(90deg, #006B3F, #41B74F 40%, #F89422 100%);
}
```

### Metric card

- tinted `linear-gradient(135deg, <tint>, #ffffff 70%)` on a rotating sequence
  (red → orange → green → bright green), 1px tinted border
- label: 10.5px uppercase, `.6px` tracking, `--faint`
- value: JetBrains Mono, `--primary-ink`, tabular

### Table

| Part | Rule |
|---|---|
| header | `#F3F7F4`, `--muted`, uppercase 10.5px, `.06em` tracking, `--border-strong` underline |
| cell | 13px, `--text`, 1px `--border` row rule, tabular numerals |
| hover | `rgba(0,107,63,.045)` |
| wrappers | `.table-wrap { overflow-x: auto }` — wide reports scroll inside the card, never the page |
| money | right aligned; negatives/arrears in `--bad`; recovered in `--teal` |

### State chips

| Kind | Fill | Text |
|---|---|---|
| neutral pill | `rgba(248,148,34,.12)` | `--accent-ink` |
| good | `#E6F2EC` | `--primary-ink` |
| warn | `#FFF4E5` | `#8A4B00` |
| bad | `#FDECEA` | `--bad` |

All pills are `border-radius: 999px` with a 1px tinted border.

---

## 5. Screens

| Route | View | Model | Notes |
|---|---|---|---|
| `/`, `/d/{range}` | `Home/Share.cshtml` | `BusinessCentralDashboardViewModel` | public board, transactions only, `ResponseCache 300` |
| `/fuel/{range}` | `Home/Fuel.cshtml` | `DashboardSectionViewModel` | depot fuel detail |
| `/fuelsummary/{range}` | `Home/FuelSummary.cshtml` | `DashboardSectionViewModel` + `Summary` | Excel/PDF export |
| `/dispatchsummary/{range}` | `Home/DispatchSummary.cshtml` | `DashboardSectionViewModel` | valid/invalid badges |
| `/waybill{s}summary/{range}` | `Home/WaybillSummary.cshtml` | `WaybillReport` | expandable trip rows |
| `/tripbook/{range}` | `Home/TripBook.cshtml` | `TripBookReport` | 3-column picker → details → settlement |
| `/loading/{range}` | `Home/Loading.cshtml` | `LoadingTripsViewModel` | pressure bars |
| `/loading/vehicles/{range}` | `Home/LoadingVehicles.cshtml` | `LoadingVehicleTripsViewModel` | per-vehicle arrivals |
| `/kmos/{range}` | `Kmos/Index.cshtml` | `KmosDashboardViewModel` | separate NAV instance, own masthead |

`Home/Index`, `Home/Fuel` legacy shell and `Privacy` still use `_Layout` + Bootstrap; they are
not part of the console design and are not linked from the command bar.

---

## 6. Print

`/fuelsummary-print`, `/waybillsummary-print` and Trip Book re-render the same view with
`ViewData["PrintMode"] = true`. The console styling must not leak into paper:

```css
@media print {
  .dash-nav { display: none !important; }
  body { padding-top: 0 !important; background: #fff !important; background-image: none !important; color: #0B1A12 !important; }
  .panel, .metric-card, .table-wrap { background: #fff !important; border: 1px solid #D5DDDD !important; box-shadow: none !important; }
  th { background: #EEF2F6 !important; color: #334155 !important; print-color-adjust: exact; }
  tr { break-inside: avoid; }
  @page { size: A4 landscape; margin: 10mm; }
}
```

Fuel Summary and Waybill Summary also offer **Excel** export, generated by
`*ExcelWriter` + `XlsxWriter` from the *same* report builder that feeds the page, so the
spreadsheet can never drift from the screen.

---

## 7. Where the CSS lives (and the debt)

Each screen is `Layout = null` with its own inline `<style>`, so **the token block is duplicated
in 9 files**. That was a deliberate "restyle in place" choice; the cost is that one palette
change means 9 edits.

Files holding a token block:

```
Views/Shared/_DashboardNav.cshtml      (menu — self-contained)
Views/Home/Share.cshtml                (+ appended "console skin" block)
Views/Home/Fuel.cshtml                 (+ appended "console skin" block)
Views/Home/FuelSummary.cshtml
Views/Home/DispatchSummary.cshtml
Views/Home/WaybillSummary.cshtml
Views/Home/TripBook.cshtml
Views/Home/Loading.cshtml
Views/Home/LoadingVehicles.cshtml
Views/Kmos/Index.cshtml                (+ appended "console skin" block)
```

### Changing the palette

1. Edit `--primary`, `--accent`, `--bg`, … in all nine files (identical text, so a find/replace
   across `Views/**/*.cshtml` works).
2. Brand literals also appear inline in a few places — search for these five and update:
   `#006b3f`, `#00512f`, `#41b74f`, `#f89422`, `#e5f2ec`.
3. Rebuild — see below.

### Building and previewing

Razor views are **compiled into the assembly** (no runtime compilation), so a CSS edit needs a
rebuild and a restart:

```powershell
cd "d:\Projects\Matatu Dashboard"
dotnet build "Matatu Dashboard.csproj" -c Release
# the apphost is blocked from outbound sockets on some dev boxes — run via the dotnet host:
$env:ASPNETCORE_ENVIRONMENT='Development'
dotnet "bin\Release\net10.0\Matatu Dashboard.dll" --urls http://localhost:8099
```

Two gotchas when reviewing changes in a browser:

- `/`, `/d/{range}` is decorated `[ResponseCache(Duration = 300)]`, so the browser serves a
  cached copy for five minutes — add `?v=2` or hard-reload.
- `Views/Kmos/Index.cshtml` positions its content with `body > *:not(.dash-nav)`, so the menu
  element must keep the `dash-nav` class name.

### Razor escaping

Inside a `.cshtml` `<style>` block, `@` starts C#. Media queries must be written `@@media`.

---

## 8. Deployment

```powershell
pwsh -File d:\Projects2\MatatuCore\deploy-dashboard-safe.ps1
```

Publishes with the known-good SDK, zips, stops **only** `MatatuDashboardPool`, extracts to
`C:\WebServices\Dashboard`, restarts the pool, and probes two URLs. The Matatu API is not
touched.

⚠️ The publish **overwrites `appsettings.json` on the server**. Before deploying, diff the
server copy against the repo — production has carried tuned values (e.g. `Waybill Trip`
`MaxItemsToLoad` was 10000 on the server while the repo still said 2000).
---

## 9. Hostnames and TLS

The same site answers on two hostnames:

| URL | Binding |
|---|---|
| `https://cityhoppa.trimline.co.ke/` | `https *:443:cityhoppa.trimline.co.ke` (SNI, Let's Encrypt) |
| `http://cityhoppa.trimline.co.ke/` | `http *:80:cityhoppa.trimline.co.ke` → 302 to HTTPS |
| `http://services.trimline.co.ke:8093` / `https://…:8094` | the original port bindings, unchanged |

Plain HTTP is redirected by `Program.cs`, **not** `UseHttpsRedirection()` — with two HTTPS
bindings on one site the framework throws
`Cannot determine the https port from IServerAddressesFeature, multiple values were found`
and every HTTP request 500s. The redirect uses an explicit map in `appsettings.json`:

```json
"HttpRedirection": { "PortMap": { "80": 443, "8093": 8094 } }
```

Two other pieces exist purely to let Let's Encrypt validate the host:

1. `/.well-known` is **excluded** from the HTTPS redirect. Redirecting the challenge to a
   certificate that does not exist yet guarantees validation can never succeed.
2. A scoped static-file handler serves `wwwroot/.well-known` with
   `ServeUnknownFileTypes = true`. ACME tokens have **no file extension**, so the normal
   handler returns 404 for them.

### Certificate renewal

`C:\ProgramData\win-acme\wacs.exe`, renewal task `win-acme renew (acme-v02.api.letsencrypt.org)`.

<!-- Keep this note: the task once pointed at C:\Tools\win-acme, an empty second copy of
     win-acme, so nothing on this server was being auto-renewed. -->

**If certificates stop renewing, check the scheduled task's `Execute` path first** — it must be
`C:\ProgramData\win-acme\wacs.exe` (that is where the renewal JSONs live). A stale task aimed at
the empty `C:\Tools\win-acme` copy exits successfully while renewing nothing.

Renewing by hand:

```powershell
& 'C:\ProgramData\win-acme\wacs.exe' --renew --baseuri 'https://acme-v02.api.letsencrypt.org/'
```

Do **not** add `--test` for unattended runs: test mode asks "Try in default browser?" and dies
with `Cannot read keys when ... console input has been redirected`.

### Related

- `C:\WebServices\Dashboards\Cityhoppa` is a **stale July copy** of this same app, served by the
  separate `Cityhoppa` site on `:8081`. Not linked from anywhere — candidate for removal.
- The Business Central CityServices OData service (`:9993`) feeds every screen except KMOS.
  When it is down the pages render `Business Central returned 400 …` banners; the dashboard is
  not at fault. A broken service publishes
  `The metadata object Table 50000 was not found` even for its own `$metadata` endpoint.