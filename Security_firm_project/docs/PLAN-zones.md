# Plan: Zones

Status: PLAN ONLY, no code yet. Date: 2026-10-14 (updated with owner decisions, 12:16 EAT).

## 1. Recommended meaning

**Zone = a named group of sites inside one organization** (confirmed by the owner) (e.g. "Nairobi CBD", "Westlands", "Mombasa Road"), optionally with one or more **zone supervisors** who oversee every site in it. This matches how security firms run operations (area/zone managers, roving supervisors, reliefs) and fits the current data:

- `models\Organization.cs` → `Sites` is already the tenant boundary; zones sit between Organization and Site.
- `models\User.cs` already has a free-text `Region` (entered on `Views\Admin\AddGuard.cshtml` / `AddSupervisor`). It is the informal version of a zone and can seed the migration.
- Supervisor scope today (`Services\IncidentAssignment.SupervisorScopeAsync`) is "the one site whose **name** equals `User.AssignedSite`, otherwise **all** org sites". There's no middle level. Zones give that middle level.

**Later extension (not in this plan): sub-zones within a site.** These are patrol areas or checkpoints (gate, perimeter, car park) with QR/NFC tags, used for patrol rounds and incident location. That is a separate `SiteArea`/`Checkpoint` table under `Site`. Keep the names distinct ("Zone" = group of sites, "Area/Checkpoint" = inside a site) to avoid confusion.

## 2. Data model

New `models\Zone.cs`:

| Column | Notes |
|---|---|
| Id | PK |
| OrganizationId | required FK → Organizations (tenant) |
| Name | required, max 100, unique per org |
| Code | optional short code, e.g. `NBO-CBD`, unique per org |
| Description | optional, max 500 |
| CenterLatitude / CenterLongitude | optional; else computed from site coordinates |
| BoundaryGeoJson | optional polygon (nvarchar(max)), phase 4 only |
| Color | optional, for map/badges |
| IsActive | soft-disable instead of delete |
| CreatedAt / CreatedBy / UpdatedAt | audit |

Changes and additions:

- **`Site.ZoneId` (int?, FK, `OnDelete Restrict`)** in `models\Site.cs`. **Decision: a site belongs to exactly one zone.**
  - The column stays nullable **only** so legacy sites can sit in the "Unassigned" bucket.
  - The app requires a zone for **new** sites and on every site edit. This is enforced in the server-side validation of `Pages\SitePages\Create/Edit` and `AdminController.AddSite/EditSite`, not by the database.
  - Use `Restrict` rather than `SetNull`, so a zone can't be deleted while it still has sites; deactivate it or move the sites first.
  - Once every site is assigned, a later optional migration can make the column NOT NULL.
- **Zone supervisor assignment.** New `ZoneSupervisor` table (ZoneId, UserId, IsLead, AssignedAt/By), unique (ZoneId, UserId).
  - **Decision: one supervisor can cover several zones.** This is a many-to-many table, not a `User.ZoneId` column.
  - **Decision: a zone can have several supervisors.** All of them receive the zone's notifications (incidents, site-change completions, cover alerts). `IsLead` is kept only as a display label (for example, "lead" on the zone card); it doesn't change who is notified.
- **Clients' zone comes from their site.**
  - A client's site is the `Site` whose `ClientUserId` is the client, as used by `Pages\Client\SiteChange.cshtml.cs`. Their zone is therefore always `Site.ZoneId`.
  - **No separate client zone field**, so the two can never disagree.
- **Telling sites apart.**
  - Add an optional short **`Site.Code`** (unique per org), e.g. `WL-012`.
  - Duplicate site names are allowed. Every site picker shows `Name · Code · Address (Zone)` so they can be told apart (§4).
- **Guards.** No new column in phase 1. A guard's zone is derived from their site. `User.AssignedSite` is a site **name** string, so renames break links. This is worth fixing separately (add `User.AssignedSiteId`), and zones make it more urgent.
- **Tenant safety.** Add a `HasQueryFilter` for `Zone` in `Data\Security_firm_projectContext.cs` like the existing `Site` filter (`TenantOrganizationId == null || OrganizationId == TenantOrganizationId`). Every zone write must check `OrganizationId == CurrentOrgId` (same pattern as `IsInCurrentTenant(Site)`).
- **Migration `AddZones`.** Creates `Zones` + `ZoneSupervisors` and adds nullable `Site.ZoneId` (indexed) plus nullable `Site.Code`. It is additive, so it is safe with the auto-migrate on startup.
- **Existing data.** No data move is needed. All sites start with `ZoneId = null`, shown as an **"Unassigned"** bucket in the UI (a virtual bucket, not a real row). An optional one-time admin action, "Suggest zones from Region", groups sites by the most common `Region` of the guards assigned to them. The admin reviews it before anything is applied.

## 3. Roles and scope

- **Admin** (`Controller\AdminController.cs`, `[Authorize(Roles = "Admin")]`): CRUD zones, assign sites to a zone, assign zone supervisors. All actions are audited through `LogAuditAsync`.
- **SuperAdmin**: sees zones per organization read-only in `Views\SuperAdmin\OrganizationDetails`.
- **Supervisor scope.** Extend `SupervisorScopeAsync` so the site list is the union of:
  1. the single `AssignedSite` (today's behaviour),
  2. all active sites in zones where the user is in `ZoneSupervisor`.

  **Decision: a supervisor with neither a direct site nor a zone sees NO sites.** This replaces today's fallback, where `SupervisorScopeAsync` returns **all org sites** when `AssignedSite` is empty or doesn't match. The helper returns an empty list, and supervisor pages show "You haven't been assigned to a zone or site yet. Contact your admin." Everything that already uses this helper inherits zone scope (and the empty scope) automatically:
  - `Pages\Supervisor\DigitalOB`, `Incidents`, `Dashboard`, `GuardDetails`
  - `IncidentAssignment.ScopedIncidents` and `EligibleGuardsAsync`
- **Guards** don't need zones. Optionally show the zone name on `Pages\Guard\Dashboard` ("Site X · Westlands zone") and the zone supervisor's contact for emergencies.
- **Clients** (`Pages\Client\Dashboard`): zones stay internal on the dashboard by default. In the **site change flow**, the client sees the zone read-only as confirmation of the site they picked (§4.8). They never choose or edit a zone.

- **Rollout impact of "no zone = no sites"** (part of phase 3):
  1. **Before release:** run a read-only check listing every supervisor per org whose scope would become empty: no `ZoneSupervisor` row, and an `AssignedSite` that is empty or doesn't match an active site. Admins assign zones (or a direct site) to them using the phase 1 Zones page, which ships first.
  2. **Admin warning:** a persistent banner on `Views\Admin\Dashboard`, `Views\Admin\Supervisors` and the Zones page, e.g. "3 supervisors have no zone or site and will see nothing", listing their names with a quick "Assign zone" link. It is also raised once as an `AdminNotification`.
  3. **Release gate:** ship phase 3 only when the check returns zero for each live org. Alternatively, keep a temporary per-org setting ("legacy all-sites fallback", default off) for one release so an org that isn't ready can opt back in, then remove it.
  4. **Incidents already assigned:** open incidents with `DigitalOB.AssignedSupervisor` pointing to an unscoped supervisor stay visible to that supervisor under "Assigned to me" (handled by `IncidentAssignment.IsAssignedTo`, independent of site scope). They also appear in the admin warning so they can be re-assigned.
  5. **Communication:** a release note to admins and supervisors explaining the change.
## 4. UI

1. **Admin › Zones** (new tab in the `Views\Admin\*` nav strip next to Sites):
   - List: name, code, number of sites, supervisors, guards on duty now, open incidents.
   - Create/edit modal; deactivate with a warning if sites are still attached.
2. **Assigning sites to zones:**
   - On `Pages\SitePages\Create/Edit` and the Add/Edit site forms in `Views\Admin\Sites`, a **required** "Zone" dropdown (active zones of the org). New sites can't be saved without one.
   - Bulk "Move selected sites to zone…" on the Zones page.
   - The "Unassigned" bucket is listed first, with a banner "N sites still need a zone".
3. **Zone supervisors:** a multi-select of the org's supervisors on the zone edit form, plus a "Zones" column on `Views\Admin\Supervisors`.
4. **Zone filters** (a "Zone" dropdown, persisted in the query string, next to the existing site filter):
   - `Views\Admin\Dashboard` and `Pages\Admin\Dashboard`
   - `Views\Admin\Attendance`
   - `Views\Admin\DigitalOB` and `Pages\DigitalOBPages\Index`
   - Supervisor incidents
   - `Views\Admin\Visitors`
   - `Views\Admin\Shifts` (uses `ShiftSchedule`)
   - The filter is implemented as `site.ZoneId == z`, so no new joins beyond Site.
5. **Zone summary card** (on the Admin Dashboard and on the Supervisor Dashboard for zone supervisors), per zone:
   - guards on duty now (open `Attendance` rows with `CheckOutTimestamp == null`)
   - open incidents by priority (`DigitalOB.Status != "Resolved"`)
   - **sites without cover**: sites in the zone with no open check-in, or fewer than the `ShiftSchedule` requirement if available
   - guards outside the geofence today (`Attendance.IsWithinGeofence == false`)
   - last supervisor visit per site (`SupervisorVisits`)
6. **Map view:** every `Site` already has `Latitude/Longitude` and a geofence radius. Show a Leaflet + OpenStreetMap map, with no API key needed, of sites coloured by zone, marking sites without cover and live guard beacons (`AdminController.LiveGpsStore`). Zone polygons are drawn only if `BoundaryGeoJson` is set. Today maps are Google embed iframes only, so this would be the first JS map. The light theme from `wwwroot\css\theme-light.css` must apply to the controls too.

7. **Pattern: "pick the site, the zone fills itself".** Wherever a user chooses a site, they choose **only the site**. The zone is resolved from `Site.ZoneId` and shown read-only, never typed or picked separately.
   - **Shared component:** one partial, `_SitePicker`, used by every form below.
     - It's a searchable dropdown/typeahead (a plain `<select>` enhanced with a small filter box, no new library needed).
     - Each option shows `Name · Code · Address` with the zone as a muted suffix.
     - After selection, a read-only line shows "Zone: Westlands (supervisor: J. Otieno)". That text comes from a small admin/client-safe JSON endpoint, `GET /Sites/{id}/ZoneInfo`, or from `data-` attributes rendered with the options.
     - **Duplicate names:** when two active sites share a name, the code and address (or "lat, lng" if there's no address) are always shown, and the server only accepts the **site id**, never a name.
   - **Guard assignment:**
     - Applies to `AdminController.AssignSite`, `Views\Admin\AddGuard` and the Assign Site modal in `Views\Admin\Index`.
     - Today these store `User.AssignedSite` as a site **name**. The picker posts the site **id**, and the guard's zone is derived from it.
     - Phase 1 adds `User.AssignedSiteId` (int?, FK) alongside the name (kept for backward compatibility). Phase 3 switches lookups such as `IncidentAssignment.EligibleGuardsAsync` and `CheckIn` to the id.
   - **Supervisor `AssignedSite`** (`Views\Admin\AddSupervisor`): same picker. Zones for supervisors are assigned on the Zones page, not here.
   - **New site creation:** no site to pick, so the **zone is chosen explicitly** (required dropdown, see item 2). This is the only place a zone is picked directly.
   - **Supervisor visit and OB forms** (`Pages\SupervisorVisitPages\Create`, `Pages\Supervisor\DigitalOB` new entry): the same picker, limited to the supervisor's scope.
8. **Client site change flow (already built; extended).** Current files:
   - `models\SiteChangeRequest.cs`, `Pages\Client\SiteChange.cshtml(.cs)`, `Pages\Admin\SiteChangeRequests.cshtml(.cs)`
   - Statuses: Pending → Approved/Rejected → Completed.

   Changes:
   - **Client picks only the site name:**
     - On `OnPostSelectSiteAsync`, the `<select asp-for="ToSiteId">` becomes the `_SitePicker` typeahead.
     - Its options are **active sites in the client's org, excluding their current site**. Exclude other clients' sites as well, unless the owner decides shared sites are allowed (§8).
     - The client searches by name. The system resolves the site record and its zone and shows "Zone: X" read-only on a confirmation step: "Move to *Site · Code · Address* in zone *X*?" with a Confirm button.
     - The server re-resolves the site and zone from the posted id and ignores any posted zone.
   - **On completion** (existing code sets `toTracked.ClientUserId`, `r.ToSiteId`, `Status = "Completed"`):
     - The client's zone changes automatically, because it is `ToSite.ZoneId`. There's no extra field to update.
     - Snapshot the zones onto the request for history: add `FromZoneId` / `ToZoneId` (int?) to `SiteChangeRequest`, so reports still show the original zones if a site later moves to another zone.
     - Include both zones in the existing audit line ("moved to Site (Zone X → Zone Y)").
   - **Admin approval view** (`Pages\Admin\SiteChangeRequests`):
     - Show **current site + current zone** for every request.
     - Approval happens **before** the client picks the new site, so the "New site / New zone" columns stay empty until completion and then show `ToSite` + `ToZone`.
     - Optional (§8): let the client name a *preferred* site in the request so the admin sees the target zone before approving.
   - **Notifications** (reuse `AdminNotification` via `CollectNotifications()` in `Data\Security_firm_projectContext.cs`, with the existing types `SiteChangeRequested` etc.):
     - on **completion**, notify the **new zone's supervisor(s)** (all rows in `ZoneSupervisor` for `ToZone`)
     - if the zone changed, also notify the **old zone's** supervisor(s)
     - admins continue to get the existing bell notification
     - Supervisor notifications need either a `UserId` target on `AdminNotification` or a small `UserNotification` table, because today notifications are per org for admins only.
## 5. Reports and alerts per zone

- **Reports** (CSV first, PDF later):
  - attendance and lateness per zone and day
  - geofence breaches
  - incident counts and resolution time per zone
  - visitor volume
  - supervisor visit coverage (% of sites visited per week)
  - guard-hours vs schedule
- **Alerts** (reuse `AdminNotification` and the bell in `Views\Shared\_Layout.cshtml`; add `ZoneId` to the notification payload or link):
  - site uncovered for more than N minutes during a scheduled shift
  - a High/Critical incident in a zone, sent to its zone supervisors
  - several geofence breaches in the zone in one shift
  - a zone with no active supervisor
  - The existing `CollectNotifications()` in the DbContext is the natural hook. Email via `IEmailSender` can come later.

## 6. Phases (rough)

| Phase | Scope | Days |
|---|---|---|
| 1 | `Zone`, `ZoneSupervisor`, `Site.ZoneId` + `Site.Code`, `User.AssignedSiteId`, migration, tenant filter; Admin Zones CRUD; **required zone on new/edited sites**; Unassigned bucket and bulk move; audit | 3.5 |
| 2 | `_SitePicker` typeahead (name · code · address, zone auto-filled read-only), duplicate-name handling; use it in guard assignment, AddGuard/AddSupervisor, supervisor visit/OB forms | 2 |
| 3 | Supervisor scope via zones (multi-zone supervisors, **no-zone = no sites**) in `SupervisorScopeAsync`; "Supervisors without a zone" admin warning + rollout checklist; switch guard lookups to `AssignedSiteId`; Supervisors page "Zones" column | 3 |
| 4 | Client site change: picker + zone confirmation step, From/ToZone snapshot, admin view with current/new zone, supervisor notifications for the new (and old) zone | 2 |
| 5 | Zone filters on dashboards, attendance, Digital OB, incidents, visitors, shifts; zone summary cards | 3 |
| 6 | Map view (Leaflet), optional polygons, theme support | 3 |
| 7 | Per-zone reports (CSV) and alerts | 3 |
| 8 | Testing (tenant isolation, scope regressions, site-change flow), pilot with one org | 2 |
| | **Total** | **about 21.5 days** (core = phases 1-5, about 13.5 days) |
## 7. Risks

- **Scope regressions.** Changing `SupervisorScopeAsync` affects every supervisor screen. Needs tests for: assigned site only, zone only, both, neither.
- **Cross-tenant leaks.** Zones need their own query filter and org checks on every write, the same as `Site`.
- **Name-based links.** `User.AssignedSite` is a site name. Phase 1/3 move to `AssignedSiteId`. Until every guard is backfilled (matching by name, then manual fixes for duplicate names), keep the name fallback.
- **Required zone on edit.** Editing a legacy site forces the admin to choose a zone. That's intended, but warn about it in the release notes.
- **Site change approval before target.** The admin approves without knowing the target zone. Accept this, or add the optional preferred site (§8).
- **Scope narrowing at release (behaviour change).** Supervisors who today rely on the "all org sites" fallback will suddenly see nothing (dashboards, Digital OB, incidents, guard details, incident assignment). Mitigation: the rollout steps in §3 (assign zones first, admin warning, release gate). Also check incidents already delegated to such supervisors (`DigitalOB.AssignedSupervisor`): they must stay visible via "assigned to me" or be re-assigned.
- **Map performance and offline.** Many sites or live beacons need clustering. OSM tiles need internet on guard phones; admin use only is recommended.

## 8. Open decisions for the owner

Decided (2026-10-14):
- Zones are groups of sites.
- A site belongs to exactly one zone, required for new sites.
- One supervisor can cover several zones.
- A zone can have several supervisors; all of them receive zone notifications.
- A supervisor with no zone and no direct site sees **no** sites (replaces the all-org-sites fallback; see the rollout steps in §3).
- Clients pick only the site; the zone is auto-resolved and shown read-only.

Still open:
1. Should the client dashboard show the zone name or the zone supervisor's contact (beyond the site change confirmation)?
2. In site change, may clients pick sites already linked to another client, or only unassigned sites? And should the request include a *preferred* site so the admin sees the target zone before approving?
3. Seed zones from the existing `Region` values, or start empty?
4. Are drawn zone boundaries (polygons) needed, or is a list of sites plus an auto-centre enough?
5. How is "site without cover" defined (any open check-in vs. the `ShiftSchedule` guard count), and after how many minutes should an alert fire?
6. Which reports come first, and should admins also receive zone alerts, in addition to all of the zone's supervisors?