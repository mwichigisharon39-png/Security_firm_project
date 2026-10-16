const { chromium } = require('playwright');
const fs = require('fs');
const path = 'C:/Users/Administrator/source/repos/Security_firm_project/_evidence';

(async () => {
  const browser = await chromium.launch({ headless: false, ignoreHTTPSErrors: true });
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1400, height: 900 } });
  const page = await context.newPage();

  // --- ITEM 5: Client ---
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'networkidle' });
  await page.fill('input[name="email"]', 'maryoti@gmail.com');
  await page.fill('input[name="password"]', 'Client@123');
  await Promise.all([
    page.waitForNavigation({ waitUntil: 'networkidle' }),
    page.click('button[type="submit"], input[type="submit"], button:has-text("Sign"), button:has-text("Login")')
  ]).catch(async () => { await page.click('form button'); await page.waitForLoadState('networkidle'); });
  await page.goto('https://localhost:7162/Client/Dashboard', { waitUntil: 'networkidle' });
  await page.screenshot({ path: path + '/item5_before_client.png', fullPage: true });

  const reasonVisible = await page.locator('#siteChangeReason').isVisible().catch(() => false);
  const panelVisible = await page.locator('#siteChangePanel').isVisible().catch(() => false);
  const reasonDisabled = await page.locator('#siteChangeReason').isDisabled().catch(() => null);
  console.log('ITEM5_BEFORE', { reasonVisible, panelVisible, reasonDisabled, url: page.url() });

  // Try submit complaint without site change
  await page.selectOption('#ComplaintForm_Subject', { label: 'General Feedback' }).catch(() => page.selectOption('select[name="ComplaintForm.Subject"]', { index: 5 }));
  await page.fill('#ComplaintForm_Description, textarea[name="ComplaintForm.Description"]', 'Item5 verify: complaint without site change ' + Date.now());
  await Promise.all([
    page.waitForNavigation({ waitUntil: 'networkidle' }),
    page.click('#complaintForm button[type="submit"]')
  ]).catch(async (e) => { console.log('submit err', e.message); await page.screenshot({ path: path + '/item5_submit_fail.png', fullPage: true }); });
  await page.screenshot({ path: path + '/item5_after_submit.png', fullPage: true });
  const success = await page.locator('.alert-success').innerText().catch(() => '');
  const danger = await page.locator('.alert-danger').innerText().catch(() => '');
  console.log('ITEM5_SUBMIT', { success, danger, url: page.url() });

  // Show change panel state
  await page.goto('https://localhost:7162/Client/Dashboard', { waitUntil: 'networkidle' });
  const changeBtn = page.locator('#btnChangeSite');
  if (await changeBtn.count()) {
    await changeBtn.click();
    await page.screenshot({ path: path + '/item5_change_panel_open.png', fullPage: true });
    console.log('ITEM5_PANEL_OPEN', {
      panelVisible: await page.locator('#siteChangePanel').isVisible(),
      reasonVisible: await page.locator('#siteChangeReason').isVisible(),
      reasonDisabled: await page.locator('#siteChangeReason').isDisabled(),
      reasonRequired: await page.locator('#siteChangeReason').getAttribute('required')
    });
  }

  // --- ITEM 8: Admin Attendance ---
  await context.clearCookies();
  await page.goto('https://localhost:7162/Account/Login', { waitUntil: 'networkidle' });
  await page.fill('input[name="email"]', 'annexadm@gmail.com');
  await page.fill('input[name="password"]', 'Admin@123');
  await Promise.all([
    page.waitForNavigation({ waitUntil: 'networkidle' }),
    page.click('form button[type="submit"], form button')
  ]).catch(async () => { await page.click('form button'); await page.waitForLoadState('networkidle'); });
  await page.goto('https://localhost:7162/Admin/Attendance', { waitUntil: 'networkidle' });
  await page.screenshot({ path: path + '/item8_before_attendance.png', fullPage: true });

  const viewButtons = page.locator('button:has-text("View Photo")');
  const noPhoto = page.locator('text=No photo');
  console.log('ITEM8_BEFORE', {
    viewPhotoCount: await viewButtons.count(),
    noPhotoCount: await noPhoto.count(),
    thumbCount: await page.locator('img[src*="/uploads/attendance/"]').count()
  });

  // Check if thumbs have naturalWidth
  const thumbInfo = await page.locator('img[src*="/uploads/attendance/"]').evaluateAll(imgs => imgs.map(i => ({ src: i.getAttribute('src'), w: i.naturalWidth, h: i.naturalHeight, complete: i.complete, display: getComputedStyle(i.closest('button')||i).display })));
  console.log('ITEM8_THUMBS', JSON.stringify(thumbInfo, null, 2));

  if (await viewButtons.count() > 0) {
    await viewButtons.first().click();
    await page.waitForTimeout(500);
    await page.screenshot({ path: path + '/item8_modal_open.png', fullPage: true });
    const modalImg = page.locator('#adminPhotoImg');
    const info = await modalImg.evaluate(i => ({ src: i.src, w: i.naturalWidth, h: i.naturalHeight, display: getComputedStyle(i).display }));
    console.log('ITEM8_MODAL', info);
  }

  await browser.close();
})().catch(e => { console.error('FATAL', e); process.exit(1); });
