# Plan: Biometric (fingerprint/face) + GPS guard check-in via WebAuthn passkeys

Status: PLAN ONLY, no code yet. Date: 2026-10-13.

## 1. Feasibility on the web
- **WebAuthn platform authenticators** let the web app trigger the phone's own fingerprint/face/screen-lock prompt. No native app or install needed; it works in the normal mobile browser (and in an installed PWA).
- Call options: `authenticatorAttachment: "platform"`, `userVerification: "required"`, `residentKey: "preferred"`. The server must reject any assertion where the UV flag is not set.
- **Android Chrome**: supported on Android 9+ with Google Play Services; uses the device fingerprint/face unlock or falls back to PIN/pattern. Passkeys sync via Google Password Manager.
- **iOS Safari**: supported on iOS 16+ (Face ID / Touch ID); passkeys sync via iCloud Keychain. Other iOS browsers use the same WebKit engine.
- **Requirements**: HTTPS only (localhost is the only exception for dev). The **RP ID** is the registrable domain (e.g. `guards.example.co.ke`) and must match the origin. Changing the domain later breaks every enrolled credential, so fix the production domain before rollout. Bare IP addresses won't work.
- We get no biometric data. The phone only reports that "the user verified locally" and signs a challenge with a key bound to that device/account.

## 2. Flow
**One-time enrollment** (guard logged in with password, ideally while a supervisor is present):
1. Guard opens "Register this phone" and the server issues registration options (challenge, RP ID, user handle = guard's Identity user id).
2. The phone shows the biometric prompt and creates a credential; the server verifies the attestation and stores the public key, credential ID, sign counter, device label and AAGUID.
3. Optional: a supervisor or admin approves the device before it can be used (recommended).

**Check-in / check-out**:
1. Guard taps Check in; the browser grabs GPS (`enableHighAccuracy`, and we record the accuracy value).
2. The server issues an assertion challenge tied to the guard, the shift, the action type and a short expiry (about 2 min).
3. The biometric prompt appears and the server verifies the signature, UV flag, counter and that the credential is active and belongs to this guard.
4. The server runs the existing site geofence check (distance from site center vs. radius, accuracy limit), then writes the attendance record with method = Biometric, credential ID, coordinates, accuracy and result.
5. Failures (outside the geofence, poor accuracy, verification failure) are logged and the guard can fall back to the current photo flow or have a supervisor override.

## 3. Night-shift policy
- For shifts flagged as night (configurable, e.g. 18:00 to 06:00 local), a valid biometric assertion plus GPS inside the geofence **replaces the photo requirement**, because night photos are often unusable.
- Day shifts keep the photo (or photo + biometric, per site setting).
- Per-site setting `CheckInMode`: PhotoOnly / BiometricOrPhoto / BiometricRequiredAtNight.
- The supervisor Digital OB shows the method used for each check-in.

## 4. Data model and migration
- `GuardDeviceCredential`: Id, UserId (FK AspNetUsers), CredentialId (varbinary, unique), PublicKey (varbinary), SignCount (uint), AaGuid, DeviceLabel, Transports, CreatedAt, LastUsedAt, ApprovedBy/ApprovedAt, RevokedAt/RevokedBy/RevokeReason, IsActive.
- `WebAuthnChallenge` (or a distributed cache entry): Id, UserId, Challenge, Purpose (Register/CheckIn/CheckOut), ShiftId, ExpiresAt, UsedAt.
- Attendance/check-in table: add `Method` (Photo/Biometric/Override), `CredentialId` (nullable FK), `GpsAccuracyMeters`, `BiometricVerified` (bool).
- Site: add `CheckInMode` and an optional `NightStart`/`NightEnd`.
- One EF migration `AddBiometricCheckIn`, applied by the existing auto-migrate on startup. All changes are additive or nullable, so it is safe on live data.

## 5. Library options
- **Fido2NetLib (`Fido2` / `Fido2.AspNet` NuGet)**: mature and explicit (options + verify APIs), works with any user store. You keep full control over storage and over binding to shift/action. **Recommended** because check-in is not login.
- **ASP.NET Core Identity passkeys (.NET 10)**: built into Identity (`IdentityUserPasskey`, SignInManager passkey APIs). It is designed for **sign-in**. It could be reused, but binding an assertion to a check-in action and our own challenge purpose is awkward. Good later if we also want passwordless login.
- Decision: Fido2NetLib for check-in; revisit Identity passkeys for login.

## 6. Admin view and device revoke
- Admin/Supervisor page "Guard devices": list per guard (label, created, last used, approved, active), plus Approve, Revoke (with reason) and Rename actions.
- A revoked credential is rejected immediately. Every action is audited and sends a notification to the guard.
- A report of check-ins by method, failures and overrides, per site and date.

## 7. Limits (be honest with management)
- It proves that **whoever can unlock the enrolled phone** was present. It does not prove HR identity. Fingerprints are not matched against an HR record.
- **Shared phones**: if two guards share a phone, or someone adds a fingerprint to it, either can check in. Policy: one enrolled phone per guard, with supervisor-witnessed enrollment.
- Phones without biometrics fall back to PIN/pattern. That still counts as "UV" and is weaker; we can't always tell the difference.
- **Synced passkeys** (iCloud/Google) may exist on other devices of the same account.
- Lost, replaced or reset phones need re-enrollment and revoking the old credential.
- GPS can be spoofed on rooted or mock-location devices; the browser cannot detect this reliably.

## 8. Anti-misuse
- Single-use, short-lived challenges bound to user + shift + action, which prevents replay.
- Check the sign counter (where non-zero) and flag regressions as possible cloning.
- Geofence plus an accuracy threshold; reject accuracy worse than about 100 m. Flag impossible travel between consecutive events.
- Limit the number of active devices per guard (default 1). Supervisor approval of new devices; alert when a new device is enrolled.
- Random photo spot-checks even on night shifts (e.g. 10%); rate limiting; audit log of all failures.

## 9. Phases (rough)
| Phase | Scope | Days |
|---|---|---|
| 0 | Decide domain/RP ID, HTTPS in all envs, policy decisions | 1 |
| 1 | Data model + migration, Fido2 setup, enrollment endpoints + UI | 3 |
| 2 | Check-in/out assertion + GPS + geofence integration | 3 |
| 3 | Night-shift policy, site CheckInMode, Digital OB display | 2 |
| 4 | Admin device view, approve/revoke, notifications, reports | 2 |
| 5 | Testing on real Android/iOS devices, pilot on one site | 3 |
| | **Total** | **about 14 days** |

## 10. Open decisions
1. Production domain / RP ID (must be final before enrollment).
2. Is supervisor approval of new devices mandatory?
3. Exact night window, and is it per site or global?
4. Is a PIN/pattern fallback acceptable as "biometric" for the night policy?
5. Allow synced passkeys, or prefer device-bound only (can't be fully enforced)?
6. Fallback when biometric fails: photo, supervisor override, or both?
7. Percentage of random photo spot-checks at night.
8. Use Identity passkeys for passwordless login later?