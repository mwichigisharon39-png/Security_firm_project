import urllib.request, urllib.parse, http.cookiejar, ssl, re, sys

ctx = ssl.create_default_context()
ctx.check_hostname = False
ctx.verify_mode = ssl.CERT_NONE

cj = http.cookiejar.CookieJar()
opener = urllib.request.build_opener(
    urllib.request.HTTPCookieProcessor(cj),
    urllib.request.HTTPSHandler(context=ctx)
)

base = "https://localhost:7162"

def get(path):
    req = urllib.request.Request(base + path, headers={"User-Agent": "verify"})
    with opener.open(req, timeout=30) as r:
        return r.getcode(), r.read().decode("utf-8", "replace"), r.geturl()

def post(path, data, headers=None):
    body = urllib.parse.urlencode(data).encode()
    h = {"User-Agent": "verify", "Content-Type": "application/x-www-form-urlencoded"}
    if headers: h.update(headers)
    req = urllib.request.Request(base + path, data=body, headers=h)
    with opener.open(req, timeout=30) as r:
        return r.getcode(), r.read().decode("utf-8", "replace"), r.geturl()

code, html, url = get("/Account/Login")
print("LOGIN_GET", code, url)
# antiforgery
m = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', html)
if not m:
    m = re.search(r'value="([^"]+)"[^>]*name="__RequestVerificationToken"', html)
token = m.group(1) if m else ""
print("TOKEN", "yes" if token else "NO")

code, html, url = post("/Account/Login", {
    "email": "annexadm@gmail.com",
    "password": "Admin@123",
    "rememberMe": "false",
    "__RequestVerificationToken": token
})
print("LOGIN_POST", code, url, "len", len(html))
print("HAS_DASHBOARD_REDIR", "/Admin" in url or "Guard Shift" in html or "Overview" in html)

# follow dashboard
code, dash, url = get("/Admin/Dashboard")
print("DASH", code, url, "len", len(dash))

checks = {
    "title_shift": "Guard Shift" in dash,
    "kiprono": "Kiprono" in dash,
    "wanjiru": "Wanjiru" in dash or "wanjiru" in dash.lower(),
    "atieno": "Atieno" in dash or "atieno" in dash.lower(),
    "westview": "westview" in dash.lower() or "Westview" in dash,
    "stocknav": "Stocknav" in dash or "stocknav" in dash.lower(),
    "active_today": "Active Today:" in dash,
    "no_guards_msg": "No guards registered" in dash,
    "total_guards": re.search(r"Total:\s*(\d+)\s*Guards", dash),
}
for k,v in checks.items():
    if hasattr(v, 'group'):
        print(k, v.group(1) if v else None)
    else:
        print(k, v)

# supervisors page
code, sup, url = get("/Admin/Supervisors")
print("SUP", code, url, "len", len(sup))
sup_checks = {
    "supervcindy": "supervcindy" in sup.lower(),
    "qasup": "qasup" in sup.lower(),
    "testgmail": "test@gmail.com" in sup.lower(),
    "westview": "westview" in sup.lower(),
    "pointview": "pointview" in sup.lower(),
    "no_supervisors": "No supervisors available" in sup,
}
for k,v in sup_checks.items():
    print("sup_"+k, v)

# guards index
code, guards, url = get("/Admin/Index")
print("GUARDS", code, "kiprono", "Kiprono" in guards, "countish", guards.lower().count("guard"))

# dump shift section snippet
idx = dash.find("Guard Shift")
print("SNIPPET:", dash[idx:idx+800].replace("\n"," ")[:800] if idx>=0 else "MISSING")
