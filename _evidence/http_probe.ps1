$ErrorActionPreference = "Continue"
$base = "https://localhost:7162"
$jarDir = "$env:TEMP\nanosec_http"
New-Item -ItemType Directory -Path $jarDir -Force | Out-Null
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
  return [pscustomobject]@{ Status=$status; Headers=$hdr; Content=$body; Location=$loc }
}

function Try-Login([string]$email, [string]$password, [string]$jar, [string]$label) {
  $og = Join-Path $jarDir ("{0}_get" -f $label)
  $rg = Curl-Req ("-c `"{0}`" -b `"{0}`" `"{1}/Account/Login`"" -f $jar, $base) $og
  $tok = Get-AntiForgery $rg.Content
  if (-not $tok) { return ("FAIL {0}: no antiforgery token (status={1})" -f $label, $rg.Status) }
  $op = Join-Path $jarDir ("{0}_post" -f $label)
  $encEmail = [uri]::EscapeDataString($email)
  $encPass = [uri]::EscapeDataString($password)
  $encTok = [uri]::EscapeDataString($tok)
  $data = "__RequestVerificationToken=$encTok&email=$encEmail&password=$encPass&rememberMe=false"
  $rp = Curl-Req ("-c `"{0}`" -b `"{0}`" -X POST -H `"Content-Type: application/x-www-form-urlencoded`" --data `"{1}`" `"{2}/Account/Login`"" -f $jar, $data, $base) $op
  $snippet = ""
  if ($rp.Content -match "Invalid email or password") { $snippet = "Invalid email or password." }
  elseif ($rp.Location) { $snippet = "Location=$($rp.Location)" }
  else {
    $flat = ($rp.Content -replace "\s+", " ")
    if ($flat.Length -gt 160) { $flat = $flat.Substring(0,160) }
    $snippet = $flat
  }
  return ("{0} email={1} pwd={2} => HTTP {3} {4}" -f $label, $email, $password, $rp.Status, $snippet)
}

$report.Add("=== (a) master password logins ===")
$pairs = @(
  @("mwichigish@gmail.com","Admin123!","sa_a1"),
  @("mwichigish@gmail.com","SuperAdmin123!","sa_a2"),
  @("mwichigish@gmail.com","Admin@123","sa_ok"),
  @("annexadm@gmail.com","Admin123!","ad_a1"),
  @("annexadm@gmail.com","SuperAdmin123!","ad_a2"),
  @("annexadm@gmail.com","Admin@123","ad_ok"),
  @("appexad@gmail.com","Admin@123","ad2_ok"),
  @("testcadm@gmail.com","Admin@123","ad3_ok"),
  @("supervcindy@gmail.com","P@ssw0rd","sup_ok"),
  @("maryoti@gmail.com","Admin@123","cl_a"),
  @("maryoti@gmail.com","Client@123","cl_b"),
  @("maryoti@gmail.com","P@ssw0rd","cl_c")
)
foreach ($p in $pairs) {
  $jar = Join-Path $jarDir ("{0}.jar" -f $p[2])
  Remove-Item $jar -ErrorAction SilentlyContinue
  $report.Add((Try-Login $p[0] $p[1] $jar $p[2]))
}

$reportPath = Join-Path $jarDir "report_a.txt"
$report | Set-Content $reportPath -Encoding UTF8
Get-Content $reportPath
