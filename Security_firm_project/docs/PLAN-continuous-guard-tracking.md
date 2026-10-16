# Plan: continuous all-day guard location tracking

Status: proposal for the owner. No code has been changed yet. Costs and effort are **rough estimates**.

## 0. Where we are today (this codebase)

- `models/Attendance.cs`: check-in GPS + `IsWithinGeofence`, optional photo, `Shift`. Check-out GPS/geofence/photo columns exist (`CheckOutLatitude`, `CheckOutLongitude`, `CheckOutWithinGeofence`, `CheckOutPhotoPath`) but `Pages/AttendancePages/CheckOut.cshtml.cs` never fills them.
- `Services/GeofenceService.cs` (`IGeofenceService`): `CalculateDistanceMeters`, `ClassifyZone` with `Site.GeofenceRadiusMeters` + `GeofenceBufferMeters` (`models/Site.cs`).
- `Controller/AdminController.cs`: `POST /Admin/UpdateGuardLocation` stores pings in the **in-memory** `LiveGpsStore` (lost on restart, nothing persisted). `GET /Admin/GuardLocation/{guardId}` feeds the admin live map (stale after 5 min). Pings are sent every 30 s only while `Pages/AttendancePages/CheckIn.cshtml` or `Pages/Guard/Dashboard.cshtml` is open.
- Auth is cookie-based (browser). There are no device tokens, no SignalR, and no background tracking.

## 1. Options

### (a) Guard phone app with background location
| | Android | iOS |
|---|---|---|
| Mechanism | Foreground service with a persistent notification ("On shift - location shared"), fused location provider | "Always" permission + background location mode; significant-change / region monitoring as a fallback |
| Limits | Battery optimisation / OEM killers (Tecno, Infinix, Xiaomi, Samsung) must be whitelisted; Android 14 foreground-service type `location`; Play Store background-location review | User must grant "Always" (2-step prompt); the OS throttles and may pause updates; App Store review needs a clear justification |
| Interval | 30-60 s on shift is realistic | Roughly 1-5 min reliable; finer intervals cost battery |

- Framework: **.NET MAUI** fits the team's C# skills and can share DTOs with this project; Flutter is the alternative with more mature background-location plugins. React Native is also viable.
- **Why not a PWA:** browsers suspend JS and geolocation when the page or tab is closed or the screen locks. There is no background geolocation API (and no periodic-sync access to location), so a PWA can't track with the page closed. That is exactly today's gap.
- Cost (estimate): about 15-25 dev days to build; Play account USD 25 one-off, Apple USD 99/yr; guards' phones (or company phones at about KES 12k-20k each for budget Android).

### (b) GPS wearables / trackers
- Devices: Teltonika (e.g. TMT250 personal tracker), Queclink (GL300-type), Concox/Jimi (GT-series) badge or pendant trackers. They send over TCP/UDP binary protocols (Teltonika Codec 8/8E, GT06) or via the vendor cloud with an HTTP webhook/API.
- Pros: hard to spoof, no guard phone dependency, SOS button, multi-day battery on some models, tamper/removal alerts on some.
- Cons: device cost (estimate **USD 40-150 each**), SIM data (estimate **KES 100-300 per device/month**), a vendor platform fee if using their cloud (estimate **USD 1-5 per device/month**), logistics (charging, handover between shifts, loss), and binding the device to the guard on duty (the device tracks itself, not the person).
- Integration: easiest via the vendor cloud webhook into our HTTP ingest. A raw TCP listener (a hosted worker parsing Codec 8 / GT06) is about 5-8 extra days and needs a public TCP port.

### (c) Hybrid (recommended)
**Android-first guard app** as the default (cheap, uses existing phones, adds selfie and presence prompts), plus **trackers as an option** for high-risk sites or guards without suitable phones. Both feed the same ingest API and `LocationPing` table, tagged with `Source`. Add iOS later if needed.

## 2. Backend in this codebase

**New model `LocationPing`** (EF migration; the app auto-migrates in `Program.cs`):
`Id (long)`, `GuardId` (canonical, via `Services/GuardIdentity.cs`), `DeviceId`, `AttendanceId?` (open shift), `SiteId?`, `RecordedAt` (device time), `ReceivedAt` (server time), `Latitude`, `Longitude`, `AccuracyM`, `SpeedMps?`, `BatteryPct?`, `Source` (App/Tracker/Web), `IsMock`, `InsideGeofence?`, `DistanceM?`.
Indexes: `(GuardId, RecordedAt)`, `(AttendanceId, RecordedAt)`, `(SiteId, RecordedAt)`. Consider partitioning or archiving by month.

**`Device` model**: `Id`, `Type` (Phone/Tracker), `Imei/InstallId`, `TokenHash`, `BoundGuardId?`, `OrganizationId`, `Active`, `LastSeenAt`, `Battery`. Admin page under Admin > Guards to register, bind, unbind and revoke devices.

**Ingest API** (`Controller/TrackingController.cs`, `[ApiController]`, separate from cookie auth):
- `POST /api/tracking/pings`: batch of up to N pings (offline buffer upload); idempotent on `(DeviceId, RecordedAt)`.
- `POST /api/tracking/vendor/{vendor}`: tracker cloud webhook (HMAC signature check).
- Auth: per-device bearer token (random, stored hashed) or short-lived JWT issued after the guard logs in on the app; JWT bearer added alongside the existing cookie scheme. Rate limiting with ASP.NET `AddRateLimiter` (per device).
- On ingest: resolve the open `Attendance` for the guard; only store pings during an open shift (privacy); run `IGeofenceService.ClassifyZone` against the shift's `Site`; write `InsideGeofence`/`DistanceM`; update the live state (replacing `LiveGpsStore`) and push to the map.

**Live map:** add SignalR (`Hubs/TrackingHub.cs`), grouped per organization; the admin map subscribes instead of polling `GuardLocation/{id}`. Keep the old endpoint as a fallback.

**Shift timeline and reports** (Admin Attendance, `Views/Admin/Attendance.cshtml`):
- Per shift: time inside the fence, time outside, gaps (no ping for more than N min), first/last ping, a map trail.
- Daily "presence score" per guard/site; CSV export.

**Alerts** (a background `IHostedService` every minute, plus on ingest) creating `AdminNotification` rows (existing bell) and supervisor notices:
- left site (outside for more than X min), no signal for more than N min, low battery (under 15%), mock location detected, shift open without pings.

**Retention:** raw pings kept 90 days (configurable), then deleted or aggregated to per-shift summaries kept with `Attendance`; a nightly cleanup job.

## 3. Anti-spoofing

- Android: `Location.isMock()` / `isFromMockProvider`, block when developer-options mock apps are active; **Play Integrity API** verdict at login and periodically (verified on the server).
- Consistency: impossible speed jumps, accuracy of exactly 0 or constant, identical repeated coordinates, `RecordedAt` far from `ReceivedAt`, cell/Wi-Fi vs GPS mismatch where available.
- Device binding: one active device per guard, bound by an admin; the token is tied to the device install; a selfie at check-in plus random presence prompts (selfie + GPS) during the shift.
- Trackers: bind the device to the guard at shift start (scan the device QR at check-in); a supervisor spot check verifies the wearer.
- Keep every raw flag (`IsMock`, anomaly reason) for audit; never overwrite the evidence.

## 4. Privacy and legal (Kenya)

- **Data Protection Act 2019**: location is personal data. Need a lawful basis (employment contract / legitimate interest, documented), purpose limitation, data minimisation, security, and data subject rights. Register with the **ODPC** as a data controller/processor if thresholds apply. A DPIA is advisable for systematic monitoring of employees.
- Written **guard notice and consent/acknowledgement**: what is tracked, when, why, who sees it, retention.
- **Track only during an open shift** (enforced server-side and in the app: start on check-in, stop on check-out); a visible notification while tracking.
- Retention as in section 2; access limited to the guard's org admins and supervisors; audit who viewed timelines.
- Vendor clouds (trackers): data processing agreement; check where data is stored (cross-border transfer rules).
- Clients should not see raw location trails, consistent with the current client restrictions.

## 5. Phased rollout (rough effort, 1 developer)

| Phase | Scope | Days |
|---|---|---|
| 0 | Quick wins in the web app: geofence check at check-out (fill the existing columns), persist web pings to `LocationPing` | 2-3 |
| 1 | Backend: `LocationPing`, `Device`, ingest API with device auth, rate limit, batching, geofence on ingest, retention job | 5-7 |
| 2 | Android app (MAUI or Flutter): login, check-in/out, foreground-service tracking, offline buffer, mock detection, Play Integrity | 12-18 |
| 3 | Shift timeline, time-inside-fence, gap report, alerts into the existing bell, SignalR live map | 5-7 |
| **Pilot** | One site, 5-10 guards, 2-4 weeks: measure ping coverage %, battery drain, false alerts | 2-3 (support) |
| 4 | Tracker option: one vendor via cloud webhook (or a TCP listener +5-8), device-to-guard binding | 4-6 |
| 5 | iOS app (optional), random presence prompts, polish | 8-12 |

Core (phases 0-3 + pilot): about **26-38 days**. With trackers and iOS: about **38-56 days**.

Pilot success criteria (proposal): at least 90% of shift minutes covered by pings, under 15% battery per 12 h shift, under 1 false "left site" alert per guard per week.

## 6. Risks and open questions for the owner

- **Phones:** do guards use their own phones (BYOD) or will the firm issue phones? This affects consent, Android models and OEM battery killers.
- **iOS needed?** What share of guards use iPhones?
- **Trackers:** which sites justify them? Budget per device and per month? Preferred vendor or local distributor?
- **Thresholds:** ping interval (30 s vs 60 s), "left site" grace minutes, "no signal" minutes, alert recipients (admin, supervisor, both).
- **Retention period** for raw pings (90 days proposed) and for summaries.
- **Hosting:** is a public HTTPS endpoint available (needed for the app and webhooks)? A TCP port for raw trackers?
- **Legal:** ODPC registration status; who drafts the guard notice and DPIA.
- Risks: OEM battery killers reduce coverage; guards turning off GPS or data (detect and alert); data cost for guards; Store review delays (allow 1-2 weeks); scale of ping volume (about 1,440-2,880 rows per guard per day) needs indexes and a cleanup job from day one.