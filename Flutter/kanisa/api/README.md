# Kanisa API (ASP.NET Core port of `S_Mobile`)

The Kanisa Flutter app now talks to `https://kanisa.trimline.co.ke/api` (this project). The legacy
.NET Framework 4.8 project in `d:\Projects\S_Mobile -Wrapper` (`KanisaController`, ASP.NET Web API 2)
still answers on `https://trimline.co.ke:4001/api` and is the origin of the ported routes.

This project is a clean ASP.NET Core (.NET 10) port of that controller. It keeps the exact
response envelope, JSON casing and enum numbering the Flutter models parse, **and adds the
three endpoints the app already calls but that the legacy API never implemented**.

## Endpoints

Legend: ✅ ported from `S_Mobile` · 🆕 added here (404 on the legacy API) · ⛔ intentionally not ported

| Method | Path | Legacy | Notes |
| --- | --- | --- | --- |
| POST | `/api/customer?phoneNo=` | ✅ | Matches on the last 9 digits; unknown phone returns `Contents: null` so the app opens registration |
| POST | `/api/register-customer` | ✅ | Create or update a member (`No` present ⇒ update) |
| GET | `/api/household-members?primaryNo=` | 🆕 | Spouse + children of the household head |
| GET | `/api/members?district=` | 🆕 | All members, optionally filtered by district code |
| GET | `/api/dashboard/member-stats` | 🆕 | Member totals per district — mirrors the BC role centre "Member Statistics" tiles |
| POST | `/api/events` | ✅ | |
| GET | `/api/voteheads` | ✅ | |
| POST | `/api/sermons` | ✅ | |
| POST | `/api/dimensions` | ✅ | App filters out `LCC` client-side; keep sending it |
| GET | `/api/stkstatus?checkoutRequestID=` | ✅ | Returns `Pending` / `Success` / `Cancelled` / `Failed` |
| POST | `/api/pushstk` | ✅ | STK push; only `Mobile`, `Document_No`, `Amount`, `Description` are honoured |
| POST | `/api/addpayment` | ✅ | Payment document + per-vote-head split after a successful STK push |
| GET | `/api/payments/history?customerNo=&limit=&offset=` | 🆕 | Backs the app's payment history screen |
| POST | `/api/payments/submit` | 🆕 | Cash / bank / manual M-Pesa records |
| POST | `/api/stkpush` | ✅ | Safaricom callback (`MpesaCallbackController`), exempt from the tenant header |
| GET | `/api/health` | 🆕 | Diagnostics: tenant, gateway mode, M-Pesa mode |
| POST | `/api/facebookphotos` | ⛔ | Had a hard-coded Facebook page token |
| POST | `/api/payments`, `/api/paymentsall` | ⛔ | Legacy BC bulk import, not called by the app |

Every endpoint except the M-Pesa callback requires the `X-Client-Identifier` header
(`kirigiti`). Unlike the legacy API — where an unknown client caused a `NullReferenceException`
and a bare HTTP 500 — a missing/unknown tenant now returns **400** with a `Results` envelope.

## Run it

```powershell
cd d:\Projects\Flutter\kanisa\api
dotnet run                      # http://localhost:5005
```

The dev box blocks outbound sockets for most apphost `.exe` files (`WSAEACCES 10013`); if
`dotnet run` misbehaves, run the DLL through the dotnet host instead:

```powershell
dotnet .\bin\Debug\net10.0\KanisaApi.dll --urls http://localhost:5005
```

Sample calls live in `KanisaApi.http`.

## Deployment (live)

**https://kanisa.trimline.co.ke** serves this API.

| Item | Value |
| --- | --- |
| Server | `main.trimline.co.ke` = **NS3164514** (51.89.234.110), Windows Server 2025 |
| IIS site / pool | site **13 `Kanisa`**, app pool `Kanisa` (No Managed Code), path `C:\Services\Kanisa` |
| Bindings | `http *:80:kanisa.trimline.co.ke` and `https *:443:kanisa.trimline.co.ke` (SNI, store `WebHosting`) |
| Runtime | .NET **10.0.11** ASP.NET Core runtime + ANCM V2 already present on the server |
| TLS | Let's Encrypt via win-acme 2.2.9, renewal `[Manual] kanisa.trimline.co.ke`, http-01 through `C:\Services\Kanisa\wwwroot\.well-known\acme-challenge` (next renewal 2027-01-01) |
| DNS | `kanisa.trimline.co.ke` already resolved to 51.89.234.110 (zone on Safaricom Business NS) |

Deploy or update:

```powershell
.\scripts\deploy.ps1          # publish + zip + stop pool + extract + start + health check
```

Notes:

- The app pool **must be stopped** before files are replaced — the running app locks
  `KanisaApi.dll` ("Access to the path ... is denied").
- `appsettings.Local.json` (with the BC password) is deployed with the site; it is not in git.
- The `.well-known/acme-challenge` path is served explicitly by the app (`Program.cs`), so
  certificate renewals never depend on IIS static-file rules.
- Port 80 is intentionally not redirected to HTTPS: it keeps ACME simple and allows the
  M-Pesa callback URL to be served over either scheme.

## Configuration (`appsettings.json`)

```jsonc
"Kanisa": {
  "Provider": "Soap",          // Stub = in-memory sample data | Soap = live Business Central
  "TenantHeader": "X-Client-Identifier",
  "Tenants": {
    "kirigiti": {
      "CompanyName": "Kirigiti PCEA",
      "BaseUrl": "http://main.trimline.co.ke:20248/kanisaService/WS/Kirigiti PCEA",
      "Username": "Mbranch", "Password": "", "Domain": "VMI2210417"   // password: appsettings.Local.json
    }
  }
},
"Mpesa": {
  "Mode": "Stub",              // Stub = simulated settlement | Daraja = real Safaricom
  "ShortCode": "", "Passkey": "", "ConsumerKey": "", "ConsumerSecret": "",
  "CallbackUrl": "https://<public-host>/api/stkpush",
  "StubSettlementSeconds": 5
}
```

Keep real credentials in `appsettings.Local.json` (git-ignored, loaded explicitly by
`Program.cs`) or user-secrets — the legacy `Settings.xml` / `settingnew.xml` shipped plaintext
NAV passwords in the repo.

## Business Central integration (live)

| Item | Value |
| --- | --- |
| Company web services root | `http://main.trimline.co.ke:20248/kanisaService/WS/Kirigiti PCEA` |
| Auth | **NTLM** — `VMI2210417\Mbranch`, password in `appsettings.Local.json` (git-ignored) |
| Client | `Infrastructure/NavSoapClient.cs` — hand-written SOAP 1.1 envelopes (no generated proxies needed) |

Published pages (read from the live WSDL, 2026-11-07):

| Page | Fields |
| --- | --- |
| `Customers` | Key, No, Name, Phone_No, Global_Dimension_1_Code/2, E_Mail, Balance_LCY, Occupation, Date_of_Birth, Baptism_Date, Baptised_by, Confirmed, Other_Information, Gender, Confirmation_Date, **Relationship**, **Household_Primary_No** |
| `Member_Groups` | Key, Customer, Global_Dimension_2_Code |
| `Payments` | Key, Document_No, Member_No, Date, Time, Amount, Details |
| `Payment_Details` | Key, Document_No, Vote_Head, Amount |
| `Vote_Heads` | Key, Code, Name, Description, isActive, defaultAmount |
| `Dimensions` | Key, Code, Name, Dimension_Code |
| `Events` | Key, Title, Date, Location |
| `Sermons` | Key, Title, Preacher, Date, Duration, ThumbNailurl |

Gotchas that cost real time:

- Page names need **underscores** (`Member_Groups`, `Payment_Details`, `Vote_Heads`); without
them BC answers 500.
- BC serialises `Gender` and `Relationship` as **strings** (`Male`, `primary`) while the app
expects **numbers** — the gateway translates in both directions.
- Empty dates arrive as `0001-01-01` and must be nulled, or the app renders year 1.
- `Read` for a missing key returns **HTTP 200 with an empty SOAP body** (not a fault);
`NavSoapClient.ReadAsync` returns null for that case.
- `Payments` links through `Member_No` and has no vote head or customer name, so
`/payments/history` joins `Payment_Details` (capped at 20 detail round-trips per call).

Verified against live data on 2026-11-07: member lookup by phone (`D00260` Paul Njoroge),
household of `D00260` (spouse + 2 children from `Household_Primary_No`), 4 active vote heads,
35 dimensions (16 `DISTRICT` / 19 `GROUPS`), payment history enriched with vote heads,
`Events`/`Sermons` pages currently empty.

`scripts/generate-bc-clients.ps1` remains available if you ever prefer generated proxies over
the hand-written client — it is not required for the current implementation.

**Writes are implemented but not exercised against production BC**: `POST /api/register-customer`,
`/api/payments/submit` and `/api/addpayment` create `Customers`, `Payments` and `Payment_Details`
rows. Try them against a test company before pointing the app at this API.

## Compatibility notes (don't break these)

- **Envelope**: `{"Code":0,"Desc":"Successful","Contents":...}` — the app reads `Code`, `Desc`, `Contents`.
- **Casing is mixed on purpose**: `CustomerDto`/`DimensionDto`/`StkStatusDto` are PascalCase;
  `PaymentDto`, `SermonDto`, `ChurchEventDto` are camelCase. Both match what the Flutter
  models read.
- **Enums are numbers**: `Gender` = `_blank_, Male, Female` → `0,1,2`;
  `CustomerRole` = `primary, spouse, child` → `0,1,2`. Reordering the C# enums breaks the app.
- **Dates** are ISO 8601 (`2026-11-07T08:42:33Z`) because the app calls `DateTime.parse`.
- `null` members are omitted (`DefaultIgnoreCondition = WhenWritingNull`), matching the
  legacy formatter.
- **`AccountReference` is capped at 12 characters** (Daraja rule). The app generates
  `KNS` + base36(epoch ms) = 11 chars; `POST /api/pushstk` clips anything longer, stores the
  clipped value on the STK transaction, and returns it as `AccountReference` so
  `/api/stkstatus` and `/api/addpayment` all agree — otherwise receipts cannot be reconciled
  to a BC payment document.

## Known gaps / next steps

- `Relationship` / `Household_Primary_No` **do exist** on the live `Customers` page, so
  `/household-members` returns real data. Records created before those fields existed have
  them blank — backfill in BC if older members should get a household view.
- No authentication: `POST /api/customer?phoneNo=` returns full member records to anyone who
  knows a phone number. Add at least an app-level signature/API key.
- `IStkTransactionStore` is in-process; move it to a table (the legacy API used
  `StkPushTransactions`) before running more than one instance.
- Testing the Flutter app against this API on an emulator needs `http://10.0.2.2:5005/api`,
  but `AndroidManifest.xml` sets `usesCleartextTraffic="false"` — use an HTTPS dev cert or a
  temporary debug-only network-security-config exception.
