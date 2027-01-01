// VeyraUI bug reports: Google Apps Script web app. Setup: README.md in this folder.
var MAX_BYTES = 70000;
var MAX_PER_DAY = 100;
var REPORT_FORMATS = ['veyraui-report', 'deskora-report'];

function doPost(e) {
  var lock = LockService.getScriptLock();
  lock.waitLock(10000);
  try {
    var body = e && e.postData ? e.postData.contents : '';
    if (!body || body.length > MAX_BYTES) return reply_(false, 'size');
    var r;
    try { r = JSON.parse(body); } catch (x) { return reply_(false, 'json'); }
    // Existing installed clients use the original report format.
    if (!r || !REPORT_FORMATS.includes(r.format) || r.version !== 1 || typeof r.description !== 'string' ||
        !/^[0-9a-f-]{36}$/.test(String(r.id))) return reply_(false, 'format');

    // a public address can be abused: cap what one day can cost
    var cache = CacheService.getScriptCache();
    var day = 'count-' + new Date().toISOString().slice(0, 10);
    var count = Number(cache.get(day) || 0);
    if (count >= MAX_PER_DAY) return reply_(false, 'limit');
    cache.put(day, String(count + 1), 21600);

    var props = PropertiesService.getScriptProperties();
    var file = DriveApp.getFolderById(props.getProperty('FOLDER_ID')).createFile('report-' + r.id + '.json', body, 'application/json');
    SpreadsheetApp.openById(props.getProperty('SHEET_ID')).getSheets()[0].appendRow([
      new Date(), cell_(r.id), cell_(r.appVersion), cell_(r.os), cell_(r.email), cell_(r.description), file.getUrl()
    ]);
    return reply_(true);
  } finally {
    lock.releaseLock();
  }
}

// text that starts like a formula must stay text in the spreadsheet
function cell_(v) {
  var s = String(v == null ? '' : v).slice(0, 4000);
  return /^[=+\-@\t\r]/.test(s) ? "'" + s : s;
}

function reply_(ok, error) {
  return ContentService.createTextOutput(JSON.stringify(ok ? { ok: true } : { ok: false, error: error }))
    .setMimeType(ContentService.MimeType.JSON);
}
