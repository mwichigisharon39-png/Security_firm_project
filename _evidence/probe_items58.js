const https = require('https');
const fs = require('fs');
const { URL } = require('url');
const agent = new https.Agent({ rejectUnauthorized: false });
const base = 'https://localhost:7162';
const out = 'C:/Users/Administrator/source/repos/Security_firm_project/_evidence';
let cookies = '';

function req(method, path, body) {
  return new Promise((resolve, reject) => {
    const u = new URL(base + path);
    const opts = { method, hostname: u.hostname, port: u.port, path: u.pathname + u.search, agent,
      headers: { 'User-Agent': 'verify', Cookie: cookies, ...(body ? { 'Content-Type': 'application/x-www-form-urlencoded', 'Content-Length': Buffer.byteLength(body) } : {}) } };
    const r = https.request(opts, res => {
      const set = res.headers['set-cookie'];
      if (set) {
        for (const c of set) {
          const nv = c.split(';')[0];
          const name = nv.split('=')[0];
          const parts = cookies.split('; ').filter(Boolean).filter(x => !x.startsWith(name + '='));
          parts.push(nv);
          cookies = parts.join('; ');
        }
      }
      let data = '';
      res.on('data', d => data += d);
      res.on('end', () => resolve({ code: res.statusCode, headers: res.headers, body: data, url: res.headers.location || path }));
    });
    r.on('error', reject);
    if (body) r.write(body);
    r.end();
  });
}

(async () => {
  let r = await req('GET', '/Account/Login');
  let m = r.body.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  let token = m[1];
  // Client login
  r = await req('POST', '/Account/Login', new URLSearchParams({ email: 'maryoti@gmail.com', password: 'Client@123', rememberMe: 'false', __RequestVerificationToken: token }).toString());
  console.log('CLIENT_LOGIN', r.code, r.url);
  r = await req('GET', '/Client/Dashboard');
  console.log('CLIENT_DASH', r.code, r.body.length);
  fs.writeFileSync(out + '/item5_client_dash_live.html', r.body);
  const dash = r.body;
  console.log('siteChangePanel', dash.includes('siteChangePanel'));
  console.log('setSiteChangeMode', dash.includes('setSiteChangeMode'));
  console.log('Reason for changing site', dash.includes('Reason for changing site'));
  console.log('disabled on reason', /id="siteChangeReason"[\s\S]{0,120}disabled/.test(dash));
  console.log('required on reason', /id="siteChangeReason"[^>]*required/.test(dash));
  console.log('Scripts section rendered', dash.includes('function setSiteChangeMode') || dash.includes('setSiteChangeMode'));
  // logout then admin
  await req('GET', '/Account/Logout');
  r = await req('GET', '/Account/Login');
  m = r.body.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  token = m[1];
  cookies = ''; // fresh
  r = await req('GET', '/Account/Login');
  m = r.body.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  token = m[1];
  r = await req('POST', '/Account/Login', new URLSearchParams({ email: 'annexadm@gmail.com', password: 'Admin@123', rememberMe: 'false', __RequestVerificationToken: token }).toString());
  console.log('ADMIN_LOGIN', r.code, r.url);
  r = await req('GET', '/Admin/Attendance');
  console.log('ATTENDANCE', r.code, r.body.length);
  fs.writeFileSync(out + '/item8_admin_attendance_live.html', r.body);
  const att = r.body;
  console.log('PhotoPath count', (att.match(/\/uploads\/attendance\//g) || []).length);
  console.log('View Photo', (att.match(/View Photo/g) || []).length);
  console.log('No photo', (att.match(/No photo/g) || []).length);
  console.log('viewAdminPhoto', att.includes('viewAdminPhoto'));
  console.log('adminPhotoModal', att.includes('adminPhotoModal'));
  console.log('Kiprono', att.includes('Kiprono'));
  // extract photo td samples
  const photos = [...att.matchAll(/src="(\/uploads\/attendance\/[^"]+)"/g)].map(x => x[1]);
  console.log('img srcs', photos);
  for (const p of photos.slice(0,5)) {
    const pr = await req('GET', p);
    console.log('PHOTO', p, pr.code, pr.body.length || (pr.headers['content-length']));
  }
  // Dashboard recent checkins photo
  r = await req('GET', '/Admin/Dashboard');
  fs.writeFileSync(out + '/item8_admin_dash_live.html', r.body);
  console.log('DASH photos', (r.body.match(/\/uploads\/attendance\//g) || []).length);
})();
