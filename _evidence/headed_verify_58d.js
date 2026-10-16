const { chromium } = require('playwright');
const path = 'C:/Users/Administrator/source/repos/Security_firm_project/_evidence';
const fs = require('fs');
(async () => {
  const browser = await chromium.launch({
    headless: true,
    ignoreHTTPSErrors: true,
    executablePath: 'C:\\\\Program Files\\\\Google\\\\Chrome\\\\Application\\\\chrome.exe',
    args: ['--ignore-certificate-errors']
  });
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1400, height: 900 } });
  const page = await context.newPage();
  page.setDefaultTimeout(25000);

  // CLIENT item5
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'domcontentloaded' });
  await page.click('#tabBtnStaff');
  await page.fill('#staffLoginForm input[name="email"]', 'maryoti@gmail.com');
  await page.fill('#staffLoginForm input[name="password"]', 'Client@123');
  await page.click('#staffLoginForm button[type="submit"]');
  await page.waitForTimeout(2500);
  await page.goto('https://localhost:7162/Client/Dashboard', { waitUntil: 'domcontentloaded' });
  await page.screenshot({ path: path + '/item5_after_fix_client.png', fullPage: true });
  const item5 = {
    hasChangeBtn: await page.locator('#btnChangeSite').count(),
    hasSiteChangePanel: await page.locator('#siteChangePanel').count(),
    hasReasonInMainForm: await page.locator('#complaintForm textarea[name="SiteChangeReason"]').count(),
    hasAltForm: await page.locator('#altSiteComplaintForm').count(),
    assignedLabel: await page.locator('text=Your assigned site').count(),
    altTitle: await page.locator('text=Complaint for a different site').count(),
  };
  console.log('ITEM5_UI', item5);

  await page.selectOption('#complaintForm select[name="ComplaintForm.Subject"]', { index: 5 });
  await page.fill('#complaintForm textarea[name="ComplaintForm.Description"]', 'Item5 post-fix main complaint ' + Date.now());
  await page.click('#complaintForm button[type="submit"]');
  await page.waitForTimeout(2500);
  await page.screenshot({ path: path + '/item5_after_fix_submit.png', fullPage: true });
  console.log('ITEM5_SUBMIT', {
    success: await page.locator('.alert-success').innerText().catch(()=>''),
    danger: await page.locator('.alert-danger').innerText().catch(()=>'')
  });

  // If alt form present, try submit with reason
  if (await page.locator('#altSiteComplaintForm').count()) {
    await page.selectOption('#altSiteComplaintForm select[name="ComplaintForm.SiteId"]', { index: 1 });
    await page.fill('#altSiteComplaintForm textarea[name="SiteChangeReason"]', 'Temporary coverage at alternate site for QA verify');
    await page.selectOption('#altSiteComplaintForm select[name="ComplaintForm.Subject"]', { index: 2 });
    await page.fill('#altSiteComplaintForm textarea[name="ComplaintForm.Description"]', 'Alt-site complaint body ' + Date.now());
    await page.click('#altSiteComplaintForm button[type="submit"]');
    await page.waitForTimeout(2500);
    await page.screenshot({ path: path + '/item5_after_fix_alt_submit.png', fullPage: true });
    console.log('ITEM5_ALT', {
      success: await page.locator('.alert-success').innerText().catch(()=>''),
      danger: await page.locator('.alert-danger').innerText().catch(()=>'')
    });
  }

  // ADMIN item8
  await context.clearCookies();
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'domcontentloaded' });
  await page.click('#tabBtnStaff');
  await page.fill('#staffLoginForm input[name="email"]', 'annexadm@gmail.com');
  await page.fill('#staffLoginForm input[name="password"]', 'Admin@123');
  await page.click('#staffLoginForm button[type="submit"]');
  await page.waitForTimeout(2500);
  await page.goto('https://localhost:7162/Admin/Attendance', { waitUntil: 'domcontentloaded' });
  await page.screenshot({ path: path + '/item8_after_fix_attendance.png', fullPage: true });
  const thumbs = await page.locator('img[src*="/uploads/attendance/"]').evaluateAll(imgs => imgs.map(i => ({src:i.getAttribute('src'), w:i.naturalWidth, h:i.naturalHeight})));
  console.log('ITEM8', {
    viewPhoto: await page.locator('button:has-text("View Photo")').count(),
    openFile: await page.locator('a[title="Open photo file"]').count(),
    noPhoto: await page.locator('text=No photo').count(),
    thumbs
  });
  if (await page.locator('button:has-text("View Photo")').count()) {
    await page.locator('button:has-text("View Photo")').first().click();
    await page.waitForTimeout(800);
    await page.screenshot({ path: path + '/item8_after_fix_modal.png', fullPage: true });
    console.log('MODAL', await page.locator('#adminPhotoImg').evaluate(i => ({src:i.src, w:i.naturalWidth, h:i.naturalHeight, display:getComputedStyle(i).display})));
  }

  // Guard check-in with synthetic photo
  await context.clearCookies();
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'domcontentloaded' });
  // guard login uses username + phone
  await page.click('#tabBtnGuard');
  await page.fill('#guardUsername', 'Kiprono.110');
  await page.fill('#guardPhoneNumber', '0735731645');
  await page.click('#btnGuardLogin');
  await page.waitForTimeout(2500);
  console.log('GUARD_LOGIN', page.url());
  await page.goto('https://localhost:7162/AttendancePages/CheckIn', { waitUntil: 'domcontentloaded' });
  // inject a minimal valid JPEG (>800 bytes) as PhotoBase64
  const jpeg = fs.readFileSync('C:/Users/Administrator/source/repos/Security_firm_project/Security_firm_project/wwwroot/uploads/attendance/guard_Kiprono.110_20261007_063508_38bfd7.jpg');
  const b64 = 'data:image/jpeg;base64,' + jpeg.toString('base64');
  await page.evaluate((dataUrl) => {
    const el = document.getElementById('PhotoBase64');
    if (el) el.value = dataUrl;
    const badge = document.getElementById('verificationBadge');
    if (badge) { badge.className='badge bg-success'; badge.textContent='Photo Verified'; }
  }, b64);
  // fill GPS near westview
  await page.fill('input[name="CheckInForm.Latitude"]', '-1.26293');
  await page.fill('input[name="CheckInForm.Longitude"]', '36.77556');
  // site
  const siteCount = await page.locator('select[name="CheckInForm.SiteId"] option').count().catch(()=>0);
  if (siteCount > 1) await page.selectOption('select[name="CheckInForm.SiteId"]', { index: 1 }).catch(()=>{});
  await page.click('button[type="submit"]');
  await page.waitForTimeout(3000);
  await page.screenshot({ path: path + '/item8_after_fix_checkin.png', fullPage: true });
  console.log('CHECKIN', {
    url: page.url(),
    success: await page.locator('.alert-success, .alert-danger, .alert-warning').allInnerTexts().catch(()=>[])
  });

  // Back to admin attendance
  await context.clearCookies();
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'domcontentloaded' });
  await page.click('#tabBtnStaff');
  await page.fill('#staffLoginForm input[name="email"]', 'annexadm@gmail.com');
  await page.fill('#staffLoginForm input[name="password"]', 'Admin@123');
  await page.click('#staffLoginForm button[type="submit"]');
  await page.waitForTimeout(2000);
  await page.goto('https://localhost:7162/Admin/Attendance', { waitUntil: 'domcontentloaded' });
  await page.screenshot({ path: path + '/item8_after_fix_attendance2.png', fullPage: true });
  console.log('ITEM8_AFTER_CHECKIN', {
    viewPhoto: await page.locator('button:has-text("View Photo")').count(),
    latestThumb: await page.locator('img[src*="/uploads/attendance/"]').first().evaluate(i => ({src:i.getAttribute('src'), w:i.naturalWidth})).catch(()=>null)
  });

  await browser.close();
  console.log('DONE');
})().catch(e => { console.error('FATAL', e); process.exit(1); });
