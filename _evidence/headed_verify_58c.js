const { chromium } = require('playwright');
const path = 'C:/Users/Administrator/source/repos/Security_firm_project/_evidence';
(async () => {
  const browser = await chromium.launch({
    headless: true,
    ignoreHTTPSErrors: true,
    executablePath: 'C:\\\\Program Files\\\\Google\\\\Chrome\\\\Application\\\\chrome.exe',
    args: ['--ignore-certificate-errors']
  });
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1400, height: 900 } });
  const page = await context.newPage();
  page.setDefaultTimeout(20000);

  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'domcontentloaded' });
  await page.click('#tabBtnStaff');
  await page.waitForTimeout(200);
  await page.fill('#staffLoginForm input[name="email"]', 'maryoti@gmail.com');
  await page.fill('#staffLoginForm input[name="password"]', 'Client@123');
  await page.click('#staffLoginForm button[type="submit"]');
  await page.waitForTimeout(2500);
  console.log('after client login', page.url());
  await page.goto('https://localhost:7162/Client/Dashboard', { waitUntil: 'domcontentloaded' });
  await page.screenshot({ path: path + '/item5_before_client.png', fullPage: true });
  console.log('ITEM5', {
    reasonVisible: await page.locator('#siteChangeReason').isVisible().catch(()=>null),
    panelVisible: await page.locator('#siteChangePanel').isVisible().catch(()=>null),
    reasonDisabled: await page.locator('#siteChangeReason').isDisabled().catch(()=>null),
    hasChangeBtn: await page.locator('#btnChangeSite').count(),
    coupledInComplaint: await page.locator('#complaintForm #siteChangePanel').count(),
    reasonInComplaintForm: await page.locator('#complaintForm #siteChangeReason').count()
  });

  await page.selectOption('#complaintForm select[name="ComplaintForm.Subject"]', { index: 5 });
  await page.fill('#complaintForm textarea[name="ComplaintForm.Description"]', 'Item5 verify complaint no site change ' + Date.now());
  await page.click('#complaintForm button[type="submit"]');
  await page.waitForTimeout(2500);
  await page.screenshot({ path: path + '/item5_after_submit.png', fullPage: true });
  console.log('SUBMIT', {
    success: await page.locator('.alert-success').innerText().catch(()=>''),
    danger: await page.locator('.alert-danger').innerText().catch(()=>''),
    url: page.url()
  });

  await page.goto('https://localhost:7162/Client/Dashboard', { waitUntil: 'domcontentloaded' });
  if (await page.locator('#btnChangeSite').count()) {
    await page.click('#btnChangeSite');
    await page.waitForTimeout(300);
    await page.screenshot({ path: path + '/item5_change_panel_open.png', fullPage: true });
    console.log('PANEL', {
      panelVisible: await page.locator('#siteChangePanel').isVisible(),
      reasonDisabled: await page.locator('#siteChangeReason').isDisabled(),
      required: await page.locator('#siteChangeReason').getAttribute('required')
    });
  }

  await context.clearCookies();
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'domcontentloaded' });
  await page.click('#tabBtnStaff');
  await page.fill('#staffLoginForm input[name="email"]', 'annexadm@gmail.com');
  await page.fill('#staffLoginForm input[name="password"]', 'Admin@123');
  await page.click('#staffLoginForm button[type="submit"]');
  await page.waitForTimeout(2500);
  await page.goto('https://localhost:7162/Admin/Attendance', { waitUntil: 'domcontentloaded' });
  await page.screenshot({ path: path + '/item8_before_attendance.png', fullPage: true });
  const thumbs = await page.locator('img[src*="/uploads/attendance/"]').evaluateAll(imgs => imgs.map(i => ({src:i.getAttribute('src'), w:i.naturalWidth, h:i.naturalHeight, btnDisplay: i.closest('button') ? getComputedStyle(i.closest('button')).display : null})));
  console.log('ITEM8', { viewPhoto: await page.locator('button:has-text("View Photo")').count(), noPhoto: await page.locator('.photo-fallback, text=No photo').count(), thumbs });
  if (await page.locator('button:has-text("View Photo")').count()) {
    await page.locator('button:has-text("View Photo")').first().click();
    await page.waitForTimeout(700);
    await page.screenshot({ path: path + '/item8_modal_open.png', fullPage: true });
    console.log('MODAL', await page.locator('#adminPhotoImg').evaluate(i => ({src:i.src, w:i.naturalWidth, h:i.naturalHeight, visible: getComputedStyle(i).display !== 'none'})));
  } else {
    console.log('NO VIEW PHOTO BUTTONS - checking cells');
    const cells = await page.locator('table tbody tr td:last-child').evaluateAll(tds => tds.slice(0,8).map(td => td.innerText));
    console.log(cells);
  }
  await browser.close();
  console.log('DONE');
})().catch(e => { console.error('FATAL', e); process.exit(1); });
