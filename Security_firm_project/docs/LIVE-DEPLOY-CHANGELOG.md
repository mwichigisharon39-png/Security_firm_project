# LIVE DEPLOY CHANGELOG

## Standing rule


## 2026-10-12 ~12:05 EAT - xrole2: OB concurrency/order, legacy rehash, Users map, AccessDenied - STAGED

- **Date/time EAT:** 2026-10-12 ~12:05
- **Status:** STAGED. Rebuilt into `bin\Debug\net10.0`; host restarted as PID 17284 on `http://0.0.0.0:5089` (replaced prior PID 18988).
- **DB backup:** `artifacts\db-backups\Security_firm_projectContext_COPYONLY_*.bak` COPY_ONLY WITH CHECKSUM; RESTORE VERIFYONLY OK (before rehash-capable build load).
- **What and why:**
  1. **OB resolve/assign order + races.** `ResolveOB` / DigitalOBPages resolve now reject already-Resolved; Assign rejects Resolved (must Reopen). Resolve uses conditional `ExecuteUpdate` (`Status != Resolved`) so concurrent resolvers get a clear "someone else" message.
  2. **Legacy plaintext login.** `UserAuthService` verifies Identity hashes; plaintext match still allowed once, then rehashes in place (no bulk migration).
  3. **In-memory Users map.** AddSupervisor / AddClient / password-reset no longer store passwords in `AccountController.Users` (empty secret; DB hash authoritative). Guard phone field unchanged.
  4. **Access Denied page.** Cookie `AccessDeniedPath` → `/Account/AccessDenied` with dedicated view (authenticated forbidden users); unauthenticated redirected to Login.
- **Files:** `Services/UserAuthService.cs`, `Controller/AdminController.cs`, `Controller/AccountController.cs`, `Controller/ClientController.cs`, `Pages/DigitalOBPages/Index.cshtml.cs`, `Program.cs`, `Views/Account/AccessDenied.cshtml`
- **Verify (headed :5089):** Client `/SitePages/Create` and `/Admin/Dashboard` → Access Denied page; anon photo 401; concurrent CloseShift on test att #60 → one win / one "someone else"; OB#25 resolve then assign blocked; double resolve blocked; OB#26 concurrent resolve → one "someone else"; legacy `xroleplain@example.com` login rehashed to `AQ…` then user deleted.
- **Rollback:** revert listed files; restore bak if needed; restart host.
- **CloseShift note:** already had optimistic `ExecuteUpdate` — confirmed under concurrent headed posts; no code change required.


Local source on DESKTOP-BUGKGO7 (`Security_firm_project`, Kestrel :5089 + LocalDB `Security_firm_projectContext`) is source of truth. Record every change here so it can be applied later. Newest first.

## 2026-10-12 ~11:45 EAT - xrole security harden (SitePages roles, /uploads gate, password hashing) - STAGED

- **Date/time EAT:** 2026-10-12 (cross-role security pass)
- **Status:** STAGED (not committed / not published). Built to `artifacts\xrole-verify-20261012` and verified on `http://127.0.0.1:5090` / LAN `:5090`. Main VS debug bin `:5089` still locked by Visual Studio — restart debugger to load into `:5089`.
- **What and why:**
  1. **SitePages authorization.** `Create` / `Edit` / `Delete` were `[Authorize]` only; `Index` allowed `Guard,Client` and its `OnPostAdd`/`OnPostDelete` had no role gate. A Client role could open Create and successfully add a site (`XROLE_CLIENT_CREATED_DELETEME` repro). Now Create/Edit/Delete/Index require `Admin,Supervisor`; Index `OnPostDelete` requires `Admin`; Index `OnPostAdd` requires Admin or Supervisor.
  2. **/uploads attendance photos.** Only `/uploads/audio` was gated. Anonymous and cross-guard GETs to `/uploads/attendance/...` returned 200. Now all `/uploads` require authentication; attendance photos: Clients 404; Guards only `guard_{username}_*` filenames; Admin/Supervisor unrestricted.
  3. **AddGuard / AddSupervisor password storage.** Both wrote plaintext into `User.PasswordHash`. Now use `PasswordHasher.HashPassword`. Legacy plaintext compare in `UserAuthService.ValidateAsync` remains for existing rows until reset.
- **Files changed:**
  - `Pages/SitePages/Create.cshtml.cs`, `Edit.cshtml.cs`, `Delete.cshtml.cs`, `Index.cshtml.cs`
  - `Program.cs` (uploads middleware)
  - `Controller/AdminController.cs` (AddGuard / AddSupervisor hashing)
- **DB migration/script:** none (no schema change). No COPY_ONLY backup taken (no DB DDL/DML migration).
- **Config/Web.config keys:** none. Did not overwrite appsettings.
- **IIS/server steps (local):** rebuild; stop VS debug host locking `bin\Debug\net10.0\Security_firm_project.dll`; restart LanHttp `:5089` profile. Verify instance used alternate out dir on `:5090`.
- **Live-deploy steps:** N/A (STAGED only; no publish).
- **Verify (headed, :5090):** Anon attendance photo → 401; Client `/SitePages*` denied; Guard `/SitePages*` denied; Guard other-guard photo denied; Supervisor `/SitePages/Create` still allowed; Client/Guard dashboards still work.
- **Rollback:** revert the five files above to pre-change content; rebuild/restart.
- **Test accounts created (keep or remove):** `xroleguard01` / phone `0700999001`; `xrolesup01@example.com`; `xroleclient01@example.com`. Disposable sites named `XROLE_*` cleaned via Admin/Sites when possible.


