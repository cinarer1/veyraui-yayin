// node test.js : runs Code.gs against small stand-ins for the Google services
const fs = require('fs'), vm = require('vm'), assert = require('assert');
const rows = [], files = [], cache = {};
const g = {
  LockService: { getScriptLock: () => ({ waitLock() {}, releaseLock() {} }) },
  CacheService: { getScriptCache: () => ({ get: k => cache[k], put: (k, v) => (cache[k] = v) }) },
  PropertiesService: { getScriptProperties: () => ({ getProperty: k => k }) },
  DriveApp: { getFolderById: () => ({ createFile: (n, b) => (files.push(n), { getUrl: () => 'u/' + n }) }) },
  SpreadsheetApp: { openById: () => ({ getSheets: () => [{ appendRow: r => rows.push(r) }] }) },
  ContentService: { MimeType: { JSON: 1 }, createTextOutput: t => ({ setMimeType: () => JSON.parse(t) }) },
};
vm.createContext(g);
vm.runInContext(fs.readFileSync(__dirname + '/Code.gs', 'utf8'), g);
const post = o => g.doPost({ postData: { contents: typeof o === 'string' ? o : JSON.stringify(o) } });
const good = { format: 'veyraui-report', version: 1, id: '12345678-1234-1234-1234-123456789012', description: '=HYPERLINK("x")' };
assert.strictEqual(post(good).ok, true);
assert.strictEqual(post({ ...good, format: g.REPORT_FORMATS[1] }).ok, true);
assert.strictEqual(rows[0][5], '\'=HYPERLINK("x")');
assert.strictEqual(post('nope').error, 'json');
assert.strictEqual(post({ ...good, id: '../x' }).error, 'format');
assert.strictEqual(post('x'.repeat(70001)).error, 'size');
for (let i = 0; i < 200; i++) post(good);
assert.strictEqual(post(good).error, 'limit');
assert.strictEqual(rows.length, 100);
console.log('report backend: OK');
