# QA FAIL fix prep — 2026-10-07 (EAT)

Applied locally on BUGKGO7 (no push). Rebuild required for view/controller changes.

## DB (applied immediately, no rebuild)
- SuperAdmin mwichigish@gmail.com (Users.Id=21): OrganizationId 1 -> NULL (column nullable; org 1 missing)
- Atieno.96 (Users.Id=42): PhoneNumber O714574563 -> 0714574563

## Code (applied; needs rebuild)
- Empty photo src placeholders -> 1x1 transparent data-URI (Admin Attendance + Guard Dashboard)
- SuperAdmin Organization/{id} missing -> redirect Index + TempData
- Bare /SuperAdmin/OrganizationDetails and /SuperAdmin/TenantPortal -> redirect Index
- Missing /org/{slug} -> redirect Index (was raw 404)
- AddGuard + ResetGuardLogin: NormalizeGuardPhone (leading O->0, digits only)

## Not product routes (QA probes; Index/nav do NOT link these)
- /Users, /PlatformUsers, /Dashboard, /Tenants, /AuditLogs, /Settings, /Secrets, /org/missing
- /Admin/Settings, /Admin/OrgSettings, /Admin/Organization, /Admin/OrganizationSettings, /Settings
No nav fix needed. Optional future: product Settings page or remove from QA known-path board.

## Rebuild
Ready for ROM/Allan rebuild of https://localhost:7162 then QA 8-fix retest.

## Extra
- SuperAdmin Index TempData banner for soft redirects
- mapsModalFrame src="" -> about:blank on Admin Attendance/Dashboard/Index
- No .git in repo root — local commit not possible; changes are on disk only
