import re, os, subprocess, urllib.parse, ssl, http.cookiejar, urllib.request
from pathlib import Path

BASE = "https://localhost:7162"
JARDIR = Path(os.environ["TEMP"]) / "nanosec_http"
JARDIR.mkdir(exist_ok=True)
REPORT = []

ctx = ssl._create_unverified_context()

def curl(args, out_stem, follow=False):
    out = JARDIR / out_stem
    hdr, body = str(out) + ".hdr", str(out) + ".body"
    cmd = ["curl.exe", "-k", "-s", "-D", hdr, "-o", body]
    if follow:
        cmd.append("-L")
    cmd += args
    subprocess.run(cmd, check=False)
    h = Path(hdr).read_text(encoding="utf-8", errors="ignore") if Path(hdr).exists() else ""
    b = Path(body).read_text(encoding="utf-8", errors="ignore") if Path(body).exists() else ""
    statuses = [int(m.group(1)) for m in re.finditer(r"HTTP/\S+\s+(\d+)", h)]
    status = statuses[-1] if statuses else 0
    loc = None
    m = re.search(r"(?im)^Location:\s*(.+)$", h)
    if m:
        loc = m.group(1).strip()
    return {"status": status, "all": statuses, "headers": h, "body": b, "loc": loc}

def antiforgery(html):
    if not html:
        return None
    m = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', html)
    if m: return m.group(1)
    m = re.search(r'value="([^"]+)"[^>]*name="__RequestVerificationToken"', html)
    return m.group(1) if m else None

def alert(html, kind):
    m = re.search(rf'(?is)alert-{kind}[^>]*>(.*?)</div>', html or "")
    return re.sub(r"\s+", " ", m.group(1)).strip() if m else None

sa_jar = str(JARDIR / "sa_ok.jar")
ad_jar = str(JARDIR / "ad_ok.jar")

# ensure jars still work; refresh if needed
def ensure_login(jar, email, password, label):
    r = curl(["-c", jar, "-b", jar, f"{BASE}/Account/Login"], f"{label}_chk")
    if r["status"] == 200 and "Logout" in (r["body"] or ""):
        return True
    # fresh login
    Path(jar).unlink(missing_ok=True)
    r = curl(["-c", jar, f"{BASE}/Account/Login"], f"{label}_get")
    tok = antiforgery(r["body"])
    data = urllib.parse.urlencode({
        "__RequestVerificationToken": tok,
        "email": email,
        "password": password,
        "rememberMe": "false",
    })
    rp = curl(["-c", jar, "-b", jar, "-X", "POST",
               "-H", "Content-Type: application/x-www-form-urlencoded",
               "--data", data, f"{BASE}/Account/Login"], f"{label}_post")
    REPORT.append(f"relogin {label}: HTTP {rp['status']} Loc={rp['loc']}")
    return rp["status"] in (302, 200)

ensure_login(sa_jar, "mwichigish@gmail.com", "Admin@123", "sa_refresh")
ensure_login(ad_jar, "annexadm@gmail.com", "Admin@123", "ad_refresh")

# (b) photos
REPORT.append("=== (b) empty/broken photo imgs ===")
pages = [
    ("Admin/Guards", f"{BASE}/Admin/Guards", ad_jar),
    ("Admin/Dashboard", f"{BASE}/Admin/Dashboard", ad_jar),
    ("Admin/Attendance", f"{BASE}/Admin/Attendance", ad_jar),
    ("Admin/Supervisors", f"{BASE}/Admin/Supervisors", ad_jar),
    ("Admin/Clients", f"{BASE}/Admin/Clients", ad_jar),
    ("SuperAdmin/Index", f"{BASE}/SuperAdmin/Index", sa_jar),
]
for name, url, jar in pages:
    r = curl(["-b", jar, url], "b_" + name.replace("/", "_"), follow=True)
    imgs = re.findall(r"<img[^>]*>", r["body"] or "", flags=re.I)
    empty = []
    for tag in imgs:
        m = re.search(r'src\s*=\s*"([^"]*)"', tag, re.I) or re.search(r"src\s*=\s*'([^']*)'", tag, re.I)
        src = m.group(1) if m else None
        if src is None or src.strip() == "" or src == "#" or re.search(r"null|undefined", src or "", re.I):
            empty.append(tag)
    REPORT.append(f"{name} HTTP {r['status']} img_count={len(imgs)} empty_or_blank={len(empty)}")
    if empty:
        sample = " || ".join(empty[:3])
        REPORT.append("  SAMPLE: " + sample[:300])
    photoish = re.findall(r"<img[^>]*(photo|avatar|profile|guard)[^>]*>", r["body"] or "", flags=re.I)
    REPORT.append(f"  photoish_imgs={len(photoish)}")
    for ph in photoish[:5]:
        REPORT.append("  PH: " + ph)

# Also scan cshtml for img patterns in source (read-only insight)
REPORT.append("--- source img patterns (Admin Guards/Dashboard views) ---")
# done later via separate reads if needed

# (c)
REPORT.append("=== (c) Assign/Delete Guard email mismatch ===")
rg = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_guards", follow=True)
tok = antiforgery(rg["body"])
REPORT.append(f"Guards page HTTP {rg['status']} token={'Y' if tok else 'N'}")
assign_forms = re.findall(r'(?is)action="[^"]*AssignSite[^"]*".*?</form>', rg["body"] or "")
delete_forms = re.findall(r'(?is)action="[^"]*DeleteUser[^"]*".*?</form>', rg["body"] or "")
REPORT.append(f"AssignSite forms={len(assign_forms)} DeleteUser forms={len(delete_forms)}")
if assign_forms:
    REPORT.append("AssignSite form SAMPLE: " + assign_forms[0][:500])
if delete_forms:
    REPORT.append("DeleteUser form SAMPLE: " + delete_forms[0][:500])
for df in delete_forms:
    for name, val in re.findall(r'name="([^"]+)"[^>]*value="([^"]*)"', df):
        REPORT.append(f"DeleteUser field {name}={val}")
for af in assign_forms:
    for name, val in re.findall(r'name="([^"]+)"[^>]*value="([^"]*)"', af):
        REPORT.append(f"AssignSite field {name}={val}")

def post_form(jar, path, fields, stem):
    # refresh token from referer page if needed - fields must include token
    data = urllib.parse.urlencode(fields)
    return curl(["-b", jar, "-c", jar, "-X", "POST",
                 "-H", "Content-Type: application/x-www-form-urlencoded",
                 "--data", data, BASE + path], stem)

if tok:
    rp = post_form(ad_jar, "/Admin/AssignSite", {
        "__RequestVerificationToken": tok,
        "guardId": "wrong.email@notreal.test",
        "siteId": "15",
        "returnUrl": "/Admin/Guards",
    }, "c_assign_wrong")
    REPORT.append(f"AssignSite wrong-email => HTTP {rp['status']} Loc={rp['loc']}")
    rf = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_assign_wrong_f", follow=True)
    REPORT.append(f"  after: err={alert(rf['body'],'danger')} ok={alert(rf['body'],'success')}")

rg2 = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_guards2", follow=True)
tok2 = antiforgery(rg2["body"])
if tok2:
    rE = post_form(ad_jar, "/Admin/AssignSite", {
        "__RequestVerificationToken": tok2,
        "guardId": "kipronosec@gmail.com",
        "siteId": "15",
        "returnUrl": "/Admin/Guards",
    }, "c_assign_email")
    REPORT.append(f"AssignSite by EMAIL => HTTP {rE['status']} Loc={rE['loc']}")
    rfE = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_assign_email_f", follow=True)
    REPORT.append(f"  result: err={alert(rfE['body'],'danger')} ok={alert(rfE['body'],'success')}")

    rg3 = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_guards3", follow=True)
    tok3 = antiforgery(rg3["body"])
    rU = post_form(ad_jar, "/Admin/AssignSite", {
        "__RequestVerificationToken": tok3,
        "guardId": "Kiprono.110",
        "siteId": "14",
        "returnUrl": "/Admin/Guards",
    }, "c_assign_user")
    REPORT.append(f"AssignSite by USERNAME => HTTP {rU['status']} Loc={rU['loc']}")
    rfU = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_assign_user_f", follow=True)
    REPORT.append(f"  result: err={alert(rfU['body'],'danger')} ok={alert(rfU['body'],'success')}")

rg4 = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_guards4", follow=True)
tok4 = antiforgery(rg4["body"])
if tok4:
    rD = post_form(ad_jar, "/Admin/DeleteUser", {
        "__RequestVerificationToken": tok4,
        "email": "nobody@notreal.test",
        "returnUrl": "/Admin/Guards",
    }, "c_del_wrong")
    REPORT.append(f"DeleteUser wrong-email => HTTP {rD['status']} Loc={rD['loc']}")
    rfD = curl(["-b", ad_jar, f"{BASE}/Admin/Guards"], "c_del_wrong_f", follow=True)
    REPORT.append(f"  result: err={alert(rfD['body'],'danger')} ok={alert(rfD['body'],'success')}")

# Probe delete with USERNAME of guard without actually deleting permanently:
# First check what the form posts. If form posts username, that's the mismatch vector.
# Do NOT delete real guard. Instead POST username and observe; if it would delete, we need to stop.
# Safer: only report form values; if form posts username for DeleteUser email field, flag as FAIL mismatch risk.

db = subprocess.check_output(
    ['sqlcmd','-S',r'(localdb)\mssqllocaldb','-d','Security_firm_projectContext','-E','-h','-1','-W','-Q',
     "SET NOCOUNT ON; SELECT Email+'|'+ISNULL(Username,'')+'|'+ISNULL(AssignedSite,'') FROM Users WHERE Email='kipronosec@gmail.com'"],
    text=True)
REPORT.append("DB after assign probes: " + db.strip())

# (d)
REPORT.append("=== (d) delete site with attendance ===")
sites = curl(["-b", ad_jar, f"{BASE}/Admin/Sites"], "d_sites", follow=True)
tokS = antiforgery(sites["body"])
REPORT.append(f"Sites page HTTP {sites['status']} token={'Y' if tokS else 'N'}")
if tokS:
    rS = post_form(ad_jar, "/Admin/DeleteSite", {
        "__RequestVerificationToken": tokS,
        "siteId": "14",
    }, "d_delsite")
    REPORT.append(f"DeleteSite siteId=14 => HTTP {rS['status']} Loc={rS['loc']}")
    if rS["status"] >= 500:
        flat = re.sub(r"\s+", " ", rS["body"] or "")
        REPORT.append("  BODY: " + flat[:400])
    rfS = curl(["-b", ad_jar, f"{BASE}/Admin/Sites"], "d_delsite_f", follow=True)
    REPORT.append(f"  follow Sites HTTP {rfS['status']} err={alert(rfS['body'],'danger')} ok={alert(rfS['body'],'success')}")
    left = subprocess.check_output(
        ['sqlcmd','-S',r'(localdb)\mssqllocaldb','-d','Security_firm_projectContext','-E','-h','-1','-W','-Q',
         "SET NOCOUNT ON; SELECT COUNT(*) FROM Site WHERE Id=14"], text=True)
    REPORT.append("  Site 14 still present count=" + left.strip())

# (e)
REPORT.append("=== (e) switch-user antiforgery ===")
# refresh SA jar first
ensure_login(sa_jar, "mwichigish@gmail.com", "Admin@123", "sa_e")
eGet = curl(["-b", sa_jar, "-c", sa_jar, f"{BASE}/Account/Login?switchUser=true"], "e_switch_get")
tokE = antiforgery(eGet["body"])
REPORT.append(f"Login?switchUser=true => HTTP {eGet['status']} token={'Y len='+str(len(tokE)) if tokE else 'N'}")
if tokE:
    rE2 = post_form(sa_jar, "/Account/Login", {
        "__RequestVerificationToken": tokE,
        "email": "annexadm@gmail.com",
        "password": "Admin@123",
        "rememberMe": "false",
    }, "e_switch_post")
    flatE = ""
    if rE2["status"] == 400:
        flatE = re.sub(r"\s+", " ", rE2["body"] or "")[:300]
    REPORT.append(f"POST Login after switchUser => HTTP {rE2['status']} Loc={rE2['loc']} {flatE}")

# without switchUser
sa2 = str(JARDIR / "sa_e2.jar")
Path(sa2).unlink(missing_ok=True)
ensure_login(sa2, "mwichigish@gmail.com", "Admin@123", "sa_e2")
eGet2 = curl(["-b", sa2, "-c", sa2, f"{BASE}/Account/Login"], "e_noswitch_get")
tokE2 = antiforgery(eGet2["body"])
REPORT.append(f"Login WITHOUT switchUser while auth => HTTP {eGet2['status']} token={'Y' if tokE2 else 'N'}")
REPORT.append(f"  switch_ui_markers={bool(re.search(r'switchUser|Switch user|Already signed in|currently signed', eGet2['body'] or '', re.I))}")
if tokE2:
    rNS = post_form(sa2, "/Account/Login", {
        "__RequestVerificationToken": tokE2,
        "email": "annexadm@gmail.com",
        "password": "Admin@123",
        "rememberMe": "false",
    }, "e_noswitch_post")
    flatNS = ""
    if rNS["status"] == 400:
        flatNS = re.sub(r"\s+", " ", rNS["body"] or "")[:250]
    REPORT.append(f"POST Login without switchUser while auth => HTTP {rNS['status']} Loc={rNS['loc']} {flatNS}")

# (f)
REPORT.append("=== (f) SuperAdmin 404 routes ===")
ensure_login(sa2, "mwichigish@gmail.com", "Admin@123", "sa_f")
saIdx = curl(["-b", sa2, f"{BASE}/SuperAdmin/Index"], "f_sa_index", follow=True)
REPORT.append(f"SuperAdmin/Index HTTP {saIdx['status']}")
hrefs = sorted(set(re.findall(r'href="([^"]+)"', saIdx["body"] or "")))
REPORT.append("Nav/hrefs (filtered):")
for h in hrefs:
    if re.search(r"SuperAdmin|/org/|Platform|Tenant|Organization|Admin", h, re.I):
        REPORT.append("  " + h)

candidates = [
  "/SuperAdmin","/SuperAdmin/Index","/SuperAdmin/Organization/6","/SuperAdmin/Organization/1",
  "/SuperAdmin/Org/annex-org","/SuperAdmin/Org/missing-slug","/org/annex-org","/org/missing",
  "/SuperAdmin/CreateOrganization","/SuperAdmin/Users","/SuperAdmin/PlatformUsers","/SuperAdmin/Dashboard",
  "/SuperAdmin/Tenants","/SuperAdmin/AuditLogs","/SuperAdmin/Settings","/SuperAdmin/AssignTenantAdmin",
  "/SuperAdmin/Secrets","/SuperAdmin/ToggleStatus"
]
for path in candidates:
    r = curl(["-b", sa2, BASE + path], "f_" + path.replace("/", "_"))
    snip = ""
    if r["status"] == 404:
        flat = re.sub(r"\s+", " ", r["body"] or "")
        if re.search(r"status code 404|Not Found|cannot be found|Page Not Found", flat, re.I):
            snip = "Not Found page"
        elif flat:
            snip = flat[:120]
    REPORT.append(f"  {path} => HTTP {r['status']} Loc={r['loc']} {snip}")

out = JARDIR / "report_bf.txt"
out.write_text("\n".join(REPORT), encoding="utf-8")
print(out.read_text(encoding="utf-8"))