import assert from 'node:assert/strict';
import { test } from 'node:test';
import { claimLine, folderLine, parseRequest, pipeName, promptLine, readyLine, reconnectDelay, themeLine, titleLine } from './protocol';

test('pipeName is per user', () => {
  assert.equal(pipeName('kim'), '\\\\.\\pipe\\vscode-tabs-kim');
});

test('parseRequest reads the three requests the helper sends', () => {
  assert.deepEqual(parseRequest('go 7'), { kind: 'go' });
  assert.deepEqual(parseRequest('new-window-any 12'), { kind: 'new-window-any', id: '12' });
  assert.deepEqual(parseRequest('new-window 3 C:\\work\\repo'), { kind: 'new-window', id: '3', folder: 'C:\\work\\repo' });
  assert.deepEqual(parseRequest('new-window 3'), { kind: 'new-window', id: '3', folder: '' });
});

test('parseRequest ignores anything else', () => {
  assert.equal(parseRequest(''), undefined);
  assert.equal(parseRequest('go'), undefined);
  assert.equal(parseRequest('new-window-any x'), undefined);
  assert.equal(parseRequest('theme'), undefined);
});

test('the outgoing lines keep the format the helper parses', () => {
  assert.equal(claimLine('5'), 'claim 5');
  assert.equal(folderLine('C:\\work'), 'folder C:\\work');
  assert.equal(folderLine(''), 'folder ');
  assert.equal(titleLine('Visual Studio Code', ' - '), 'title Visual Studio Code\t - ');
  assert.equal(promptLine(true), 'prompt 1');
  assert.equal(promptLine(false), 'prompt 0');
  assert.equal(readyLine(true), 'ready 1');
  assert.equal(readyLine(false), 'ready 0');
  assert.equal(themeLine({ delay: 500, glass: 100, bar: '#3c3c3c', tabActiveBorder: '' }), 'theme delay=500 glass=100 bar=#3c3c3c tabActiveBorder=');
});

test('reconnectDelay doubles after a quick drop, up to 30 seconds', () => {
  assert.equal(reconnectDelay(125, 50), 250);
  assert.equal(reconnectDelay(20000, 50), 30000);
  assert.equal(reconnectDelay(30000, 50), 30000);
});

test('reconnectDelay starts over after a connection that held', () => {
  assert.equal(reconnectDelay(8000, 10001), 125);
  assert.equal(reconnectDelay(8000, 10000), 16000);
});
