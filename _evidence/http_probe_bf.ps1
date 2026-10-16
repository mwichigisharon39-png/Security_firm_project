$ErrorActionPreference = "Continue"
$base = "https://localhost:7162"
$jarDir = "$env:TEMP\nanosec_http"
$report = New-Object System.Collections.Generic.List[string]

function Get-AntiForgery([string]$html) {
  if ($null -eq $html) { return $null }
  if ($html -match 'name="__RequestVerificationToken"[^>]*value="([^"]+)"') { return $Matches[1] }
  if ($html -match 'value="([^"]+)"[^>]*name="__RequestVerificationToken"') { return $Matches[1] }
  return $null
}

function Curl-Req {
  param([string]$ArgsLine, [string]$OutFile)
  $cmd = "curl.exe -k -s -D `"$OutFile.hdr`" -o `"$OutFile.body`" $ArgsLine"
  cmd /c $cmd | Out-Null
  $hdr = Get-Content "$OutFile.hdr" -Raw -ErrorAction SilentlyContinue
  $body = Get-Content "$OutFile.body" -Raw -ErrorAction SilentlyContinue
  $status = 0
  if ($hdr -match "HTTP/\S+\s+(\d+)") { $status = [int]$Matches[1] }
  $loc = $null
  if ($hdr -match "(?im)^Location:\s*(.+)$") { $loc = $Matches[1].Trim() }
  # follow redirects manually for final status when needed
  return [pscustomobject]@{ Status=$status; Headers=$hdr; Content=$body; Location=$loc }
}

function Curl-Follow {
  param([string]$ArgsLine, [string]$OutFile)
  $cmd = "curl.exe -k -s -L -D `"$OutFile.hdr`" -o `"$OutFile.body`" $ArgsLine"
  cmd /c $cmd | Out-Null
  $hdr = Get-Content "$OutFile.hdr" -Raw -ErrorAction SilentlyContinue
  $body = Get-Content "$OutFile.body" -Raw -ErrorAction SilentlyContinue
  $statuses = [regex]::Matches($hdr, "HTTP/\S+\s+(\d+)") | ForEach-Object { [int]$_.Groups[1].Value }
  $final = if ($statuses.Count) { $statuses[-1] } else { 0 }
  return [pscustomobject]@{ Status=$final; AllStatus=($statuses -join ","); Headers=$hdr; Content=$body }
}

$saJar = Join-Path $jarDir "sa_ok.jar"
$adJar = Join-Path $jarDir "ad_ok.jar"

# --- (b) empty photo imgs ---
$report.Add("=== (b) empty/broken photo imgs ===")
$pages = @(
  @{ Name="Admin/Guards"; Url="$base/Admin/Guards"; Jar=$adJar },
  @{ Name="Admin/Dashboard"; Url="$base/Admin/Dashboard"; Jar=$adJar },
  @{ Name="Admin/Attendance"; Url="$base/Admin/Attendance"; Jar=$adJar },
  @{ Name="Admin/Supervisors"; Url="$base/Admin/Supervisors"; Jar=$adJar },
  @{ Name="Admin/Clients"; Url="$base/Admin/Clients"; Jar=$adJar },
  @{ Name="SuperAdmin/Index"; Url="$base/SuperAdmin/Index"; Jar=$saJar },
  @{ Name="Guard/Dashboard"; Url="$base/Guard/Dashboard"; Jar=$adJar }
)
foreach ($p in $pages) {
  $o = Join-Path $jarDir ("b_" + ($p.Name -replace "[/\\]","_"))
  $r = Curl-Follow ("-b `"{0}`" `"{1}`"" -f $p.Jar, $p.Url) $o
  $imgs = [regex]::Matches($r.Content, "<img[^>]*>", "IgnoreCase")
  $empty = @()
  foreach ($m in $imgs) {
    $tag = $m.Value
    $src = $null
    if ($tag -match 'src\s*=\s*"([^"]*)"') { $src = $Matches[1] }
    elseif ($tag -match "src\s*=\s*'([^']*)'") { $src = $Matches[1] }
    if ($null -eq $src -or $src.Trim() -eq "" -or $src -eq "#" -or $src -match "null|undefined") {
      $empty += $tag
    }
  }
  $report.Add(("{0} HTTP {1} img_count={2} empty_or_blank={3}" -f $p.Name, $r.Status, $imgs.Count, $empty.Count))
  if ($empty.Count -gt 0) {
    $sample = ($empty | Select-Object -First 3) -join " || "
    if ($sample.Length -gt 300) { $sample = $sample.Substring(0,300) }
    $report.Add("  SAMPLE: $sample")
  }
  # also flag img with photo-related class/alt that have bad src
  $photoish = [regex]::Matches($r.Content, "<img[^>]*(photo|avatar|profile|guard)[^>]*>", "IgnoreCase")
  if ($photoish.Count -gt 0) {
    $report.Add(("  photoish_imgs={0}" -f $photoish.Count))
    foreach ($ph in ($photoish | Select-Object -First 5)) { $report.Add("  PH: " + $ph.Value) }
  }
}

# --- (c) Assign/Delete Guard email mismatch ---
$report.Add("=== (c) Assign/Delete Guard email mismatch ===")
# Get antiforgery from Guards page
$og = Join-Path $jarDir "c_guards"
$rg = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) $og
$tok = Get-AntiForgery $rg.Content
$report.Add(("Guards page HTTP {0} token={1}" -f $rg.Status, $(if($tok){"Y"}else{"N"})))

# Capture form field names around AssignSite / DeleteUser
$assignForms = [regex]::Matches($rg.Content, "(?is)action=\"[^\"]*AssignSite[^\"]*\".*?</form>")
$deleteForms = [regex]::Matches($rg.Content, "(?is)action=\"[^\"]*DeleteUser[^\"]*\".*?</form>")
$report.Add(("AssignSite forms={0} DeleteUser forms={1}" -f $assignForms.Count, $deleteForms.Count))
if ($assignForms.Count -gt 0) {
  $f = $assignForms[0].Value
  if ($f.Length -gt 500) { $f = $f.Substring(0,500) }
  $report.Add("AssignSite form SAMPLE: $f")
}
if ($deleteForms.Count -gt 0) {
  $f = $deleteForms[0].Value
  if ($f.Length -gt 500) { $f = $f.Substring(0,500) }
  $report.Add("DeleteUser form SAMPLE: $f")
}

# Probe AssignSite with WRONG email (typo) - should fail gracefully, not assign wrong user
if ($tok) {
  $op = Join-Path $jarDir "c_assign_wrong"
  $encTok = [uri]::EscapeDataString($tok)
  $data = "__RequestVerificationToken=$encTok&guardId=" + [uri]::EscapeDataString("wrong.email@notreal.test") + "&siteId=15&returnUrl=" + [uri]::EscapeDataString("/Admin/Guards")
  $rp = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Admin/AssignSite`"" -f $adJar, $data, $base) $op
  $report.Add(("AssignSite wrong-email => HTTP {0} Location={1}" -f $rp.Status, $rp.Location))
  # follow to see TempData
  $of = Join-Path $jarDir "c_assign_wrong_follow"
  $rf = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) $of
  $err = if ($rf.Content -match "(?is)alert-danger[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "no alert-danger" }
  $ok = if ($rf.Content -match "(?is)alert-success[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "no alert-success" }
  $report.Add(("  after AssignSite wrong: err={0} ok={1}" -f $err, $ok))
}

# Probe AssignSite with EMAIL vs USERNAME for real guard Kiprono.110 / kipronosec@gmail.com
# First assign using email (intended) then using username - observe which works
# Re-get token
$rg2 = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) (Join-Path $jarDir "c_guards2")
$tok2 = Get-AntiForgery $rg2.Content
if ($tok2) {
  $encTok2 = [uri]::EscapeDataString($tok2)
  # Use EMAIL as guardId
  $dataE = "__RequestVerificationToken=$encTok2&guardId=" + [uri]::EscapeDataString("kipronosec@gmail.com") + "&siteId=15&returnUrl=" + [uri]::EscapeDataString("/Admin/Guards")
  $rE = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Admin/AssignSite`"" -f $adJar, $dataE, $base) (Join-Path $jarDir "c_assign_email")
  $report.Add(("AssignSite by EMAIL kipronosec@gmail.com site=15 => HTTP {0} Loc={1}" -f $rE.Status, $rE.Location))
  $rfE = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) (Join-Path $jarDir "c_assign_email_f")
  $errE = if ($rfE.Content -match "(?is)alert-danger[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $okE = if ($rfE.Content -match "(?is)alert-success[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $report.Add(("  result: err={0} ok={1}" -f $errE, $okE))

  $rg3 = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) (Join-Path $jarDir "c_guards3")
  $tok3 = Get-AntiForgery $rg3.Content
  $encTok3 = [uri]::EscapeDataString($tok3)
  # Use USERNAME as guardId
  $dataU = "__RequestVerificationToken=$encTok3&guardId=" + [uri]::EscapeDataString("Kiprono.110") + "&siteId=14&returnUrl=" + [uri]::EscapeDataString("/Admin/Guards")
  $rU = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Admin/AssignSite`"" -f $adJar, $dataU, $base) (Join-Path $jarDir "c_assign_user")
  $report.Add(("AssignSite by USERNAME Kiprono.110 site=14 => HTTP {0} Loc={1}" -f $rU.Status, $rU.Location))
  $rfU = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) (Join-Path $jarDir "c_assign_user_f")
  $errU = if ($rfU.Content -match "(?is)alert-danger[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $okU = if ($rfU.Content -match "(?is)alert-success[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $report.Add(("  result: err={0} ok={1}" -f $errU, $okU))
}

# DeleteUser with WRONG email (safe - no delete). Then delete with username when form might expect email - observe
$rg4 = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) (Join-Path $jarDir "c_guards4")
$tok4 = Get-AntiForgery $rg4.Content
if ($tok4) {
  $encTok4 = [uri]::EscapeDataString($tok4)
  $dataD = "__RequestVerificationToken=$encTok4&email=" + [uri]::EscapeDataString("nobody@notreal.test") + "&returnUrl=" + [uri]::EscapeDataString("/Admin/Guards")
  $rD = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Admin/DeleteUser`"" -f $adJar, $dataD, $base) (Join-Path $jarDir "c_del_wrong")
  $report.Add(("DeleteUser wrong-email => HTTP {0} Loc={1}" -f $rD.Status, $rD.Location))
  $rfD = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Guards`"" -f $adJar, $base) (Join-Path $jarDir "c_del_wrong_f")
  $errD = if ($rfD.Content -match "(?is)alert-danger[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $okD = if ($rfD.Content -match "(?is)alert-success[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $report.Add(("  result: err={0} ok={1}" -f $errD, $okD))
}

# Inspect what value the Delete form posts for the guard (email vs username)
if ($deleteForms.Count -gt 0) {
  foreach ($df in $deleteForms) {
    if ($df.Value -match 'name="email"\s+value="([^"]*)"') {
      $report.Add(("DeleteUser hidden email value={0}" -f $Matches[1]))
    } elseif ($df.Value -match 'name="email"[^>]*value="([^"]*)"') {
      $report.Add(("DeleteUser email value={0}" -f $Matches[1]))
    } else {
      $inputs = [regex]::Matches($df.Value, 'name="([^"]+)"[^>]*value="([^"]*)"')
      foreach ($i in $inputs) { $report.Add(("DeleteUser field {0}={1}" -f $i.Groups[1].Value, $i.Groups[2].Value)) }
    }
  }
}
if ($assignForms.Count -gt 0) {
  foreach ($af in $assignForms) {
    $inputs = [regex]::Matches($af.Value, 'name="([^"]+)"[^>]*(?:value="([^"]*)")?')
    foreach ($i in $inputs) { $report.Add(("AssignSite field {0}={1}" -f $i.Groups[1].Value, $i.Groups[2].Value)) }
  }
}

# DB check after assign mutations (read-only)
$sql = sqlcmd -S "(localdb)\mssqllocaldb" -d Security_firm_projectContext -E -h -1 -W -Q "SET NOCOUNT ON; SELECT Email, Username, AssignedSite FROM Users WHERE Email='kipronosec@gmail.com'"
$report.Add("DB after assign probes: $sql")

# --- (d) delete site with attendance ---
$report.Add("=== (d) delete site with attendance ===")
$sitesPage = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Sites`"" -f $adJar, $base) (Join-Path $jarDir "d_sites")
$tokS = Get-AntiForgery $sitesPage.Content
$report.Add(("Sites page HTTP {0} token={1}" -f $sitesPage.Status, $(if($tokS){"Y"}else{"N"})))
if ($tokS) {
  $encTokS = [uri]::EscapeDataString($tokS)
  # site 14 westview has attendance
  $dataS = "__RequestVerificationToken=$encTokS&siteId=14"
  $rS = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Admin/DeleteSite`"" -f $adJar, $dataS, $base) (Join-Path $jarDir "d_delsite")
  $report.Add(("DeleteSite siteId=14 => HTTP {0} Loc={1}" -f $rS.Status, $rS.Location))
  # if 500, body snippet
  if ($rS.Status -ge 500) {
    $flat = ($rS.Content -replace "\s+", " ")
    if ($flat.Length -gt 400) { $flat = $flat.Substring(0,400) }
    $report.Add("  BODY: $flat")
  }
  $rfS = Curl-Follow ("-b `"{0}`" `"{1}/Admin/Sites`"" -f $adJar, $base) (Join-Path $jarDir "d_delsite_f")
  $errS = if ($rfS.Content -match "(?is)alert-danger[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $okS = if ($rfS.Content -match "(?is)alert-success[^>]*>(.*?)</div>") { ($Matches[1] -replace "\s+"," ").Trim() } else { "none" }
  $report.Add(("  follow Sites HTTP {0} err={1} ok={2}" -f $rfS.Status, $errS, $okS))
  # confirm site still exists
  $siteLeft = sqlcmd -S "(localdb)\mssqllocaldb" -d Security_firm_projectContext -E -h -1 -W -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM Site WHERE Id=14"
  $report.Add("  Site 14 still present count=$siteLeft")
}

# --- (e) switch-user antiforgery ---
$report.Add("=== (e) switch-user antiforgery ===")
# While authenticated as SuperAdmin, GET Login?switchUser=true then POST login as Admin with that token
$eGet = Curl-Req ("-b `"{0}`" -c `"{0}`" `"{1}/Account/Login?switchUser=true`"" -f $saJar, $base) (Join-Path $jarDir "e_switch_get")
$tokE = Get-AntiForgery $eGet.Content
$report.Add(("Login?switchUser=true as SuperAdmin session => HTTP {0} token={1}" -f $eGet.Status, $(if($tokE){"Y len="+$tokE.Length}else{"N"})))
if ($tokE) {
  $encTokE = [uri]::EscapeDataString($tokE)
  $dataE2 = "__RequestVerificationToken=$encTokE&email=" + [uri]::EscapeDataString("annexadm@gmail.com") + "&password=" + [uri]::EscapeDataString("Admin@123") + "&rememberMe=false"
  $rE2 = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Account/Login`"" -f $saJar, $dataE2, $base) (Join-Path $jarDir "e_switch_post")
  $flatE = ""
  if ($rE2.Status -eq 400) {
    $flatE = (($rE2.Content -replace "\s+"," ").Substring(0, [Math]::Min(300, (($rE2.Content -replace "\s+"," ").Length))))
  }
  $report.Add(("POST Login after switchUser => HTTP {0} Loc={1} {2}" -f $rE2.Status, $rE2.Location, $flatE))
}

# Contrast: without switchUser while still potentially authenticated
# Re-login SuperAdmin fresh
Remove-Item (Join-Path $jarDir "sa_e2.jar") -ErrorAction SilentlyContinue
$sa2 = Join-Path $jarDir "sa_e2.jar"
# reuse login helper inline
$lg = Curl-Req ("-c `"{0}`" `"{1}/Account/Login`"" -f $sa2, $base) (Join-Path $jarDir "e_relogin_get")
$tokL = Get-AntiForgery $lg.Content
$dataL = "__RequestVerificationToken=" + [uri]::EscapeDataString($tokL) + "&email=" + [uri]::EscapeDataString("mwichigish@gmail.com") + "&password=" + [uri]::EscapeDataString("Admin@123") + "&rememberMe=false"
$lp = Curl-Req ("-c `"{0}`" -b `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Account/Login`"" -f $sa2, $dataL, $base) (Join-Path $jarDir "e_relogin_post")
$report.Add(("Fresh SuperAdmin login => HTTP {0} Loc={1}" -f $lp.Status, $lp.Location))
# Authenticated GET Login WITHOUT switchUser then POST
$eGet2 = Curl-Req ("-b `"{0}`" -c `"{0}`" `"{1}/Account/Login`"" -f $sa2, $base) (Join-Path $jarDir "e_noswitch_get")
$tokE2 = Get-AntiForgery $eGet2.Content
$report.Add(("Login WITHOUT switchUser while auth => HTTP {0} token={1}" -f $eGet2.Status, $(if($tokE2){"Y"}else{"N"})))
# Check if page shows switch UI
$hasSwitch = $eGet2.Content -match "switchUser|Switch user|Already signed in|currently signed"
$report.Add(("  switch_ui_markers={0}" -f $hasSwitch))
if ($tokE2) {
  $dataNS = "__RequestVerificationToken=" + [uri]::EscapeDataString($tokE2) + "&email=" + [uri]::EscapeDataString("annexadm@gmail.com") + "&password=" + [uri]::EscapeDataString("Admin@123") + "&rememberMe=false"
  $rNS = Curl-Req ("-b `"{0}`" -c `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Account/Login`"" -f $sa2, $dataNS, $base) (Join-Path $jarDir "e_noswitch_post")
  $flatNS = ""
  if ($rNS.Status -eq 400) { $flatNS = (($rNS.Content -replace "\s+"," ").Substring(0,[Math]::Min(250,(($rNS.Content -replace "\s+"," ").Length)))) }
  $report.Add(("POST Login without switchUser while auth => HTTP {0} Loc={1} {2}" -f $rNS.Status, $rNS.Location, $flatNS))
}

# --- (f) SuperAdmin bare 404 routes ---
$report.Add("=== (f) SuperAdmin 404 routes ===")
# Parse nav links from SuperAdmin Index + layout
$saIdx = Curl-Follow ("-b `"{0}`" `"{1}/SuperAdmin/Index`"" -f $sa2, $base) (Join-Path $jarDir "f_sa_index")
$report.Add(("SuperAdmin/Index HTTP {0}" -f $saIdx.Status))
$hrefs = [regex]::Matches($saIdx.Content, 'href="([^"]+)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
$report.Add("Nav/hrefs found:")
foreach ($h in $hrefs) { if ($h -match "SuperAdmin|/org/|Platform|Tenant|Organization") { $report.Add("  $h") } }

$candidates = @(
  "/SuperAdmin",
  "/SuperAdmin/Index",
  "/SuperAdmin/Organization/6",
  "/SuperAdmin/Organization/1",
  "/SuperAdmin/Org/annex-org",
  "/SuperAdmin/Org/missing-slug",
  "/org/annex-org",
  "/org/missing",
  "/SuperAdmin/CreateOrganization",
  "/SuperAdmin/Users",
  "/SuperAdmin/PlatformUsers",
  "/SuperAdmin/Dashboard",
  "/SuperAdmin/Tenants",
  "/SuperAdmin/AuditLogs",
  "/SuperAdmin/Settings",
  "/SuperAdmin/AssignTenantAdmin",
  "/SuperAdmin/Secrets",
  "/SuperAdmin/ToggleStatus"
)
foreach ($path in $candidates) {
  $r = Curl-Req ("-b `"{0}`" `"{1}{2}`"" -f $sa2, $base, $path) (Join-Path $jarDir ("f_" + ($path -replace "[/\\]","_")))
  $snip = ""
  if ($r.Status -eq 404) {
    $flat = ($r.Content -replace "\s+", " ")
    if ($flat -match "status code 404|Not Found|cannot be found|Page Not Found") { $snip = "Not Found page" }
    elseif ($flat.Length -gt 0) { $snip = $flat.Substring(0, [Math]::Min(120, $flat.Length)) }
  }
  $report.Add(("  {0} => HTTP {1} Loc={2} {3}" -f $path, $r.Status, $r.Location, $snip))
}

$pathOut = Join-Path $jarDir "report_bf.txt"
$report | Set-Content $pathOut -Encoding UTF8
Get-Content $pathOut
