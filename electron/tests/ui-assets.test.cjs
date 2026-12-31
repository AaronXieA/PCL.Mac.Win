const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../ui');

test('UI icon masks match their bundled source assets', () => {
  const css = fs.readFileSync(path.join(root, 'icons.css'), 'utf8');
  const masks = [...css.matchAll(/\.(\w+) \{ --icon: url\("data:image\/svg\+xml;base64,([^"]+)"\); \}/g)];
  assert.ok(masks.length > 20);
  for (const [, name, data] of masks) {
    const normalize = text => text.replace(/\r\n/g, '\n');
    assert.equal(normalize(Buffer.from(data, 'base64').toString('utf8')),
      normalize(fs.readFileSync(path.join(root, 'assets', name + '.svg'), 'utf8')), name);
  }
});
test('UI image references are bundled', () => {
  const script = fs.readFileSync(path.join(root, 'ui.js'), 'utf8');
  for (const match of script.matchAll(/(?:image|profile)\([^\n]*?'([^']+\.(?:png|svg))'/g)) {
    assert.ok(fs.existsSync(path.join(root, 'assets', match[1])), match[1]);
  }
});
