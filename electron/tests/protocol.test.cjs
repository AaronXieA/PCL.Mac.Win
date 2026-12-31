const test = require('node:test');
const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

test('backend state responds over JSON without exposing credentials', async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'pcl-backend-test-'));
  try {
    const dll = path.resolve(__dirname, '../../PCL.Windows.Backend/bin/Release/net10.0/PCL.Windows.Backend.dll');
    const response = await new Promise((resolve, reject) => {
      const child = spawn('dotnet', [dll], { env: { ...process.env, PCL_DATA_DIRECTORY: dir } });
      let output = '', error = '';
      child.stdout.on('data', b => output += b);
      child.stderr.on('data', b => error += b);
      child.on('error', reject);
      child.on('close', code => code === 0 ? resolve(JSON.parse(output.trim())) : reject(new Error(error)));
      child.stdin.end(JSON.stringify({ op: 'state' }) + '\n');
    });
    assert.equal(response.ok, true);
    assert.ok(Array.isArray(response.result.instances));
    assert.equal(response.result.settings.accountMode, '离线');
    assert.equal('accessToken' in response.result, false);
  } finally { fs.rmSync(dir, { recursive: true, force: true }); }
});
