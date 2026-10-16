import re, os, subprocess, urllib.parse
from pathlib import Path
BASE="https://localhost:7162"
JARDIR=Path(os.environ["TEMP"])/"nanosec_http"
REPORT=[]

def curl(args, stem, follow=False):
    out=JARDIR/stem
    hdr,body=str(out)+".hdr", str(out)+".body"
    cmd=["curl.exe","-k","-s","-D",hdr,"-o",body]+(["-L"] if follow else [])+args
    subprocess.run(cmd, check=False)
    h=Path(hdr).read_text(encoding="utf-8", errors="ignore") if Path(hdr).exists() else ""
    b=Path(body).read_text(encoding="utf-8", errors="ignore") if Path(body).exists() else ""
    statuses=[int(m.group(1)) for m in re.finditer(r"HTTP/\S+\s+(\d+)", h)]
    status=statuses[-1] if statuses else 0
    loc=None
    m=re.search(r"(?im)^Location:\s*(.+)$", h)
    if m: loc=m.group(1).strip()
    return {"status":status,"body":b,"loc":loc}

def antiforgery(html):
    m=re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', html or "")
    return m.group(1) if m else None

def alert(html, kind):
    m=re.search(rf"(?is)alert-{kind}[^>]*>(.*?)</div>", html or "")
    return re.sub(r"\s+"," ", m.group(1)).strip() if m else None

sa=str(JARDIR/"sa_walk.jar")
Path(sa).unlink(missing_ok=True)
r=curl(["-c",sa, f"{BASE}/Account/Login"],"w_login")
tok=antiforgery(r["body"])
data=urllib.parse.urlencode({"__RequestVerificationToken":tok,"email":"mwichigish@gmail.com","password":"Admin@123","rememberMe":"false"})
curl(["-c",sa,"-b",sa,"-X","POST","-H","Content-Type: application/x-www-form-urlencoded","--data",data,f"{BASE}/Account/Login"],"w_post")

idx=curl(["-b",sa,f"{BASE}/SuperAdmin/Index"],"w_idx",follow=True)
REPORT.append(f"SuperAdmin/Index HTTP {idx['status']}")
forms=re.findall(r"(?is)<form[^>]*>.*?</form>", idx["body"] or "")
REPORT.append(f"forms={len(forms)}")
for i,f in enumerate(forms):
    action=re.search(r'action="([^"]*)"', f)
    REPORT.append(f"form{i} action={action.group(1) if action else None}")
    if "CreateOrganization" in f or "organization" in f.lower():
        REPORT.append("  CREATE_ORG_FORM: "+re.sub(r"\s+"," ",f)[:450])

for oid in [6,7,8,9,1]:
    r=curl(["-b",sa,f"{BASE}/SuperAdmin/Organization/{oid}"],f"w_org{oid}",follow=True)
    REPORT.append(f"Org/{oid} HTTP {r['status']} body_len={len(r['body'] or '')}")
    if r["status"]==200:
        REPORT.append(f"  AssignTenantAdmin={'AssignTenantAdmin' in (r['body'] or '')}")

for slug in ["annex-org","appex-complex","testcom","qa-preprod-org-187024"]:
    r=curl(["-b",sa,f"{BASE}/org/{slug}"],f"w_slug_{slug}",follow=True)
    REPORT.append(f"/org/{slug} HTTP {r['status']}")

for path in ["/SuperAdmin/Index","/Admin/Dashboard","/Admin/Guards"]:
    r=curl([f"{BASE}{path}"], "w_unauth_"+path.replace("/","_"))
    REPORT.append(f"UNAUTH GET {path} => HTTP {r['status']} Loc={r['loc']}")

# no AF create org
r=curl(["-b",sa,"-X","POST","-H","Content-Type: application/x-www-form-urlencoded","--data","name=X&contactEmail=x@y.com",f"{BASE}/SuperAdmin/CreateOrganization"],"w_create_noaf")
REPORT.append(f"CreateOrganization no AF => HTTP {r['status']} Loc={r['loc']}")
if r["status"]>=400:
    REPORT.append("  body: "+re.sub(r"\s+"," ", r["body"] or "")[:220])

ad=str(JARDIR/"ad_ok.jar")
# refresh admin
Path(ad).unlink(missing_ok=True)
r=curl(["-c",ad,f"{BASE}/Account/Login"],"ad_re")
tok=antiforgery(r["body"])
data=urllib.parse.urlencode({"__RequestVerificationToken":tok,"email":"annexadm@gmail.com","password":"Admin@123","rememberMe":"false"})
curl(["-c",ad,"-b",ad,"-X","POST","-H","Content-Type: application/x-www-form-urlencoded","--data",data,f"{BASE}/Account/Login"],"ad_re_post")

g=curl(["-b",ad,f"{BASE}/Admin/Guards"],"w_guards",follow=True)
names=re.findall(r"Delete guard <strong>([^<]+)</strong>", g["body"] or "")
REPORT.append("Guards delete targets: "+", ".join(names))
emails=sorted(set(re.findall(r"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}", g["body"] or "")))
REPORT.append("Guards page emails: "+", ".join(emails[:30]))

# DeleteUser with username Atieno.96 - DO NOT actually delete if it would succeed on real user.
# Probe with confirmation of what happens: actually ROM created this for testing - still avoid delete.
# Instead POST and if success we'd have deleted - use a dry approach: only report form values.

phone=subprocess.check_output(["sqlcmd","-S",r"(localdb)\mssqllocaldb","-d","Security_firm_projectContext","-E","-h","-1","-W","-Q",
"SET NOCOUNT ON; SELECT ISNULL(PhoneNumber,'') FROM Users WHERE Email='kipronosec@gmail.com'"], text=True).strip().splitlines()[0].strip()
phash=subprocess.check_output(["sqlcmd","-S",r"(localdb)\mssqllocaldb","-d","Security_firm_projectContext","-E","-h","-1","-W","-Q",
"SET NOCOUNT ON; SELECT CASE WHEN PasswordHash=PhoneNumber THEN 'HASH_EQ_PHONE' ELSE 'HASH_NE_PHONE' END + '|' + CASE WHEN PasswordHash=Username THEN 'HASH_EQ_USER' ELSE 'HASH_NE_USER' END FROM Users WHERE Email='kipronosec@gmail.com'"], text=True).strip().splitlines()[0].strip()
REPORT.append(f"Guard phone_len={len(phone)} {phash}")

gj=str(JARDIR/"g.jar"); Path(gj).unlink(missing_ok=True)
r=curl(["-c",gj,f"{BASE}/Account/Login"],"w_glogin")
tok=antiforgery(r["body"])
data=urllib.parse.urlencode({"__RequestVerificationToken":tok,"username":"Kiprono.110","phoneNumber":phone,"rememberMe":"false"})
rp=curl(["-c",gj,"-b",gj,"-X","POST","-H","Content-Type: application/x-www-form-urlencoded","--data",data,f"{BASE}/Account/GuardLogin"],"w_gpost")
REPORT.append(f"GuardLogin Kiprono.110 => HTTP {rp['status']} Loc={rp['loc']}")

att=curl(["-b",ad,f"{BASE}/Admin/Attendance"],"w_att",follow=True)
m=re.search(r'(?is)id="adminPhotoImg".{0,250}', att["body"] or "")
REPORT.append("adminPhotoImg: "+(re.sub(r"\s+"," ", m.group(0))[:240] if m else "MISSING"))

# Try login new QA admin with common passwords
for pwd in ["Admin@123","Admin123!","QA@12345","P@ssw0rd","Test@123"]:
    j=str(JARDIR/"qa.jar"); Path(j).unlink(missing_ok=True)
    r=curl(["-c",j,f"{BASE}/Account/Login"],"qa_g")
    tok=antiforgery(r["body"])
    data=urllib.parse.urlencode({"__RequestVerificationToken":tok,"email":"qaadmin192088@example.com","password":pwd,"rememberMe":"false"})
    rp=curl(["-c",j,"-b",j,"-X","POST","-H","Content-Type: application/x-www-form-urlencoded","--data",data,f"{BASE}/Account/Login"],"qa_p")
    REPORT.append(f"QA admin pwd={pwd} => HTTP {rp['status']} Loc={rp['loc']}")
    if rp.get("loc") and "Admin" in (rp["loc"] or ""):
        break

# Atieno guard login via username+phone
aphone=subprocess.check_output(["sqlcmd","-S",r"(localdb)\mssqllocaldb","-d","Security_firm_projectContext","-E","-h","-1","-W","-Q",
"SET NOCOUNT ON; SELECT ISNULL(PhoneNumber,'') FROM Users WHERE Username='Atieno.96'"], text=True).strip().splitlines()[0].strip()
REPORT.append(f"Atieno phone_len={len(aphone)}")
if aphone:
    j=str(JARDIR/"at.jar"); Path(j).unlink(missing_ok=True)
    r=curl(["-c",j,f"{BASE}/Account/Login"],"at_g")
    tok=antiforgery(r["body"])
    data=urllib.parse.urlencode({"__RequestVerificationToken":tok,"username":"Atieno.96","phoneNumber":aphone,"rememberMe":"false"})
    rp=curl(["-c",j,"-b",j,"-X","POST","-H","Content-Type: application/x-www-form-urlencoded","--data",data,f"{BASE}/Account/GuardLogin"],"at_p")
    REPORT.append(f"GuardLogin Atieno.96 => HTTP {rp['status']} Loc={rp['loc']}")

hrefs=sorted(set(re.findall(r'href="([^"]+)"', idx["body"] or "")))
REPORT.append("ALL SuperAdmin Index hrefs:")
for h in hrefs:
    REPORT.append("  "+h)

out=JARDIR/"report_walk.txt"
out.write_text("\n".join(REPORT), encoding="utf-8")
print(out.read_text(encoding="utf-8"))