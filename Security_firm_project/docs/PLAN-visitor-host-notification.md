# Visitor host selection and email notification

Status: IMPLEMENTED (MVP) - 15 Oct 2026 (EAT). Migrations: `AddStaffDirectoryAndVisitorHost`, then `AddStaffMemberZone`.
This document describes the final design as built. Items under "Not built / later" were in the original plan but are deliberately out of the MVP.

## 1. Staff directory (`StaffMember`, table `StaffMembers`)
Hosts (people visitors come to see) are usually not app users, so they have their own table.

| Field | Notes |
|---|---|
| Id, OrganizationId | tenant-scoped; global query filter on OrganizationId (same pattern as Zone/ShiftSchedule) |
| ZoneId (nullable) | optional link to a zone; with no SiteId the host is offered at every site in that zone |
| SiteId (nullable) | optional link to a site; when set, ZoneId is saved as the site's zone (a site is in at most one zone) |
| Name (120) | required |
| Position (100) | required, e.g. "Secretary"; several people may share a position |
| OfficeLocation (200) | e.g. "Block B, 2nd floor, Room 204"; shown prominently to the guard |
| Email (256) | optional, but needed for "Notify host" |
| Phone (30) | optional |
| IsActive | inactive hosts are hidden from the guard dropdowns, history keeps them |
| CreatedAt, UpdatedAt, UpdatedBy | audit |

- **Scope rule** (visitor form at site S in zone Z): staff with SiteId = S, plus staff with no site and ZoneId = Z, plus staff with no site and no zone (org-wide). For site-linked staff the site's *current* zone is authoritative (shown in the Zone column), so moving a site between zones needs no staff update.
- FKs use NoAction / ClientSetNull (avoids SQL Server multiple-cascade-path errors). Deleting a staff member clears `Visitor.HostStaffId` first (snapshots remain); deleting a site keeps its staff linked to the site's zone (SiteId = null); deleting a zone clears staff ZoneId.
- **Screen:** Admin portal > **Staff Directory** tab (`/Admin/Staff`, `AdminController.Staff`), placed after "Visitors" in the admin nav on every admin page. Admin-only.
  - Add form, inline edit (collapse row), activate/deactivate, delete, filter by zone/site/search, show inactive; Zone and Site columns.
  - Zone dropdown ("All zones (org-wide)", "Standalone / no zone", org zones) and Site dropdown: choosing a zone filters the sites (Standalone shows sites with no zone); choosing a site sets the zone to the site's zone. The server re-validates that the site belongs to the chosen zone (or is standalone).
  - **CSV import** (`POST /Admin/ImportStaffCsv`): header `Name,Position,OfficeLocation,Email,Phone,Zone,Site` (Zone/Site = names, optional; the site must be in the zone if both are given). Existing Name+Position rows are updated, others added; invalid rows are skipped and reported. Limits 2 MB / 2,000 rows.
  - Every change writes an AuditLog entry (category "Staff Directory").
- Supervisors cannot manage or view the directory screen in the MVP (AdminController is Admin-only); they and guards see hosts only through the visitor-log dropdowns.

## 2. Visitor log form (`Pages/VisitorPages/Index`, Guard + Supervisor)
- The page loads active hosts of the caller's org that match the scope rule above for any of the caller's allowed sites, and embeds them as JSON (id, name, position, office, siteId, zoneId, hasEmail, plus a site-to-zone map; email/phone are never sent to the browser).
- Two linked dropdowns:
  - **By name** ("Name - Position"): selecting a person fills the position dropdown and shows the office.
  - **By position**: narrows the name list to people with that position; if exactly one, that person is auto-selected; if several, the guard is prompted to choose the name.
  - Changing the Site re-filters both lists.
  - **"Other (not in list)"** reveals manual Host name (required), position and office (optional).
- The office location is shown in a highlighted "Direct visitor to" box, and repeated in the success message after logging.
- Server-side: a chosen `HostStaffId` must be active, in the same organization as the selected site, and match the scope rule for that site. Otherwise a manual host name is required.
- **Visitor columns added** (all nullable, additive): `HostStaffId` (FK), `HostPosition` (100), `HostOffice` (200), `HostNotifiedAt` (EAT wall-clock like TimeIn), `HostNotifiedBy` (120). `HostName` remains and stores the snapshot name. Snapshots keep history readable if the directory changes.
- **Lists:** the guard/supervisor visitor list and the admin Visitors list show host name, position, office and "Notified at ..." when applicable.

## 3. Host email is required BEFORE logging (pre-log notification)
- The visitor form has a **Send email to host** button. It is enabled only when visitor name, site and host (plus host email when needed) are filled. **Log Visitor stays disabled** until the email has been sent; the form then shows "Email sent to <host> at HH:mm EAT".
- Host email: directory hosts use their directory email. For "Other" hosts, and for directory hosts with no email on file, a **Host email** field appears and is required; without an email the visitor cannot be logged (clear message shown). The typed email is used only for this send; it is not stored on the visit (no extra column/migration).
- The button posts the form by AJAX (antiforgery token included, photo excluded) to `OnPostSendHostEmailAsync`, which re-validates scope/site/host, sends via `IEmailSender` + `VisitorHostNotifier` (visitor name, company, purpose, site, time EAT; no ID number, phone or photo) and returns a **Data Protection time-limited token** (`ITimeLimitedDataProtector`, purpose `VisitorHostNotify.v1`, 30 minutes).
- Token payload: nonce, send time (EAT), and a key binding guard id, site id, host (directory id or "other"), host name, host email and visitor name.
- `OnPostAddAsync` rejects the log unless the token is present, unexpired, matches the current guard/site/host/email/visitor name, and has not been used. Nonces are single-use (in-memory set, pruned after 1 hour; a restart forgets used nonces, bounded by the 30-minute lifetime). The saved visit gets `HostNotifiedAt` = send time and `HostNotifiedBy` = guard.
- Changing visitor name, site, host, host email, company or purpose after sending clears the token in the browser and requires re-sending (the server independently rejects changed name/site/host/email).
- If SMTP is not configured or the send fails, a clear error is shown and **logging stays blocked** (operational risk: an email outage stops visitor logging; there is no bypass).

### 3b. Notify host from the list (legacy visits)
- On the visitor list, a **Notify host** button appears only for visits with a directory host that were never notified (visits logged before the pre-log requirement). It is disabled (with tooltip) when the host has no email.
- Handler `OnPostNotifyHostAsync(id)`:
  - Scope: the visit must be in the caller's allowed sites (guards: assigned site; supervisors: org sites) plus the tenant query filter.
  - Refuses if already notified, host has no email, or SMTP is not configured (`IEmailSender.IsConfigured`).
  - Duplicate protection: `HostNotifiedAt`/`HostNotifiedBy` are claimed with a conditional `UPDATE ... WHERE HostNotifiedAt IS NULL` before sending, so double clicks or two guards cannot send twice; on send failure the claim is released and the guard is told to call the host.
- Email (via existing `IEmailSender` / `SmtpEmailSender`, built in `Services/VisitorHostNotifier.cs`, HTML-encoded):
  - Subject: "Visitor for you at {Site}: {VisitorName}".
  - Body: visitor name, company (if any), purpose, arrival time (EAT, Africa/Nairobi), gate/site (name + address), organization name.
  - No ID number, phone or photo is included (data minimisation, Kenya DPA 2019).

## 4. Configuration
- SMTP uses the existing `Email` section (`Enabled`, `Host`, `Port`, `UseSsl`, `FromName`, `FromAddress`, `Username`, `Password`; secrets via user-secrets or `Email__*` env vars). Defaults are `Enabled=false`, so **nothing sends until SMTP is configured**; the button then reports "Email is not configured".
- For development set `Email:Enabled=true` and `Email:PickupDirectory` to write `.eml` files instead of sending.
- For Gmail use an App Password (about 500 messages/day); switch to a SendGrid/Mailgun SMTP relay later without code changes.

## 5. Not built / later
- Automatic notification on check-in and a background queue with retries/Resend (MVP is a manual, one-shot button).
- Check-out email, SMS (Africa's Talking), host approve/deny links (phase 2), client self-service for contacts, supervisor management of the directory.
- Host opt-out flag and retention/anonymisation jobs (follow visitor-log retention when decided).
